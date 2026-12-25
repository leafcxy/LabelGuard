using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using ZXing;

namespace LabelGuard
{
    public partial class MainWindow : Window
    {
        private readonly BackgroundWorker worker = new BackgroundWorker();
        private ScanImage current;
        private int selectedIndex = -1;
        private string copyText = String.Empty;
        private readonly List<int> wrapMarks = new List<int>();

        private readonly Action<string> writeClipboard;
        private readonly System.Windows.Threading.DispatcherTimer copyFeedback = new System.Windows.Threading.DispatcherTimer();

        public MainWindow() : this(WriteClipboardOnce) { }

        internal MainWindow(Action<string> writer)
        {
            InitializeComponent();
            GsLegend.ToolTip = BarcodeText.Label('\u001D').ToolTip;
            RsLegend.ToolTip = BarcodeText.Label('\u001E').ToolTip;
            EotLegend.ToolTip = BarcodeText.Label('\u0004').ToolTip;
            writeClipboard = writer;
            copyFeedback.Interval = TimeSpan.FromMilliseconds(1500);
            copyFeedback.Tick += delegate { ResetCopyFeedback(); };
            Closed += delegate { copyFeedback.Stop(); };
            worker.DoWork += ReadInBackground;
            worker.RunWorkerCompleted += ReadCompleted;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            // 仅请求系统为当前窗口绘制深色标题栏；老系统仍使用原生窗口边框。
            if (Environment.OSVersion.Version.Major < 6 || SystemParameters.HighContrast) return;
            const int UseImmersiveDarkMode = 20;
            int enabled = 1;
            try
            {
                DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, UseImmersiveDarkMode, ref enabled, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        private void ChooseImage(object sender, RoutedEventArgs e)
        {
            if (worker.IsBusy) return;
            OpenFileDialog picker = new OpenFileDialog();
            picker.Title = "打开标签图片";
            picker.Filter = "标签图片|*.jpg;*.jpeg;*.png;*.bmp";
            if (picker.ShowDialog(this) == true) LoadImage(picker.FileName);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && selecting)
            {
                CancelSelection();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                ChooseImage(sender, e);
            }
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = !worker.IsBusy && e.Data.GetDataPresent(DataFormats.FileDrop) &&
                (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (worker.IsBusy) return;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            LoadImage(files != null && files.Length == 1 ? files[0] : null);
        }

        private void LoadImage(string path)
        {
            if (worker.IsBusy) return;
            // 先清掉上一张的所有结果，避免操作员把旧内容看成新结果。
            CancelSelection();
            original = null;
            region = Int32Rect.Empty;
            originalIndex = -1;
            DrawFrame(Rect.Empty);
            UpdateRegionTools();
            ClearResults();
            Preview.Source = null;
            Placeholder.Visibility = Visibility.Visible;
            Dimensions.Text = String.Empty;
            FileLabel.Text = String.IsNullOrEmpty(path) ? "尚未打开图片" : Path.GetFileName(path);
            FileLabel.ToolTip = path;
            string ext = String.IsNullOrEmpty(path) ? "" : Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".bmp")
            {
                MessageForImage("请一次选择一张 JPG、PNG 或 BMP 图片。");
                return;
            }
            OpenButton.IsEnabled = false;
            Hint.Text = Status.Text = "正在读取图片…";
            worker.RunWorkerAsync(path);
        }

        private static void ReadInBackground(object sender, DoWorkEventArgs e)
        {
            RegionJob job = e.Argument as RegionJob;
            e.Result = job == null ? ImageReader.Read((string)e.Argument) : ImageReader.ReadRegion(job.Image, job.Area);
        }

        private void MessageForImage(string message)
        {
            Hint.Text = message;
            Status.Text = "未读取到条码内容";
        }

        private void ReadCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            OpenButton.IsEnabled = true;
            UpdateRegionTools();
            Exception error = e.Error;
            if (error != null)
            {
                if (error is InvalidDataException) MessageForImage(error.Message);
                else if (error is UnauthorizedAccessException) MessageForImage("无法访问文件，请检查读取权限。");
                else if (error is IOException) MessageForImage("文件不存在或正被占用，请关闭占用它的程序后重试。");
                else if (error is OutOfMemoryException) MessageForImage("图片过大或已损坏，请裁剪图片或重新导出。");
                else MessageForImage("无法读取此图片，请另存为 PNG，或换一张更清晰的图片。");
                return;
            }

            ScanImage scan = (ScanImage)e.Result;
            if (region.IsEmpty)
            {
                // 即使整图没有识别结果，也要保留原图供用户框选。
                original = scan;
                Preview.Source = scan.Preview;
                Placeholder.Visibility = Visibility.Collapsed;
                Dimensions.Text = scan.Width + " × " + scan.Height + " px";
            }
            ShowResults(scan);
        }

        private void ClearResults()
        {
            current = null;
            selectedIndex = -1;
            MarkerLayer.Children.Clear();
            CodeNavigator.Visibility = Visibility.Collapsed;
            ClearDetails();
        }

        private void ShowResults(ScanImage scan)
        {
            current = scan;
            UpdateRegionTools();
            int count = scan.Codes.Count;
            if (count == 0)
            {
                MessageForImage(region.IsEmpty ? "整图未识别到条码。点击“框选识别”，拖框选中条码并留少量空白。" :
                    "选区内未识别到条码。请重新框选，确保条码完整且四周留有空白。");
                return;
            }
            if (count == 1)
            {
                SelectCode(0);
                return;
            }

            CodeNavigator.Visibility = Visibility.Visible;
            CodePosition.Text = "共 " + count + " 个条码";
            Hint.Text = "识别到 " + count + " 个条码，请点击图片上的绿点查看内容。";
            Status.Text = "请选择要查看的条码。";
            for (int i = 0; i < count; i++)
            {
                Button marker = new Button();
                marker.Style = (Style)Resources["CodeMarker"];
                marker.ToolTip = "条码 " + (i + 1) + "  ·  " + FormatName(scan.Codes[i].Code);
                System.Windows.Automation.AutomationProperties.SetName(marker, (string)marker.ToolTip);
                marker.Click += MarkerClick;
                MarkerLayer.Children.Add(marker);
            }
            PositionMarkers();
            if (region.IsEmpty && originalIndex >= 0) SelectCode(originalIndex);
        }

        private void ClearDetails()
        {
            Hint.Visibility = EmptyFields.Visibility = Visibility.Visible;
            wrapMarks.Clear();
            FormatLabel.Text = RawText.Text = copyText = String.Empty;
            Highlighted.Inlines.Clear();
            TokenScroll.ScrollToHome();
            Fields.Items.Clear();
            FieldLabel.Text = "按控制符分行";
            ResetCopyFeedback();
            CopyButton.IsEnabled = false;
        }

        private static string FormatName(Result code)
        {
            switch (code.BarcodeFormat)
            {
                case BarcodeFormat.DATA_MATRIX: return "Data Matrix";
                case BarcodeFormat.QR_CODE: return "QR Code";
                case BarcodeFormat.CODE_93: return "Code 93";
                case BarcodeFormat.CODE_128: return "Code 128";
                default: return code.BarcodeFormat.ToString();
            }
        }

        private void MarkerLayerSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (dragStart.HasValue) CancelSelection();
            ShowRegion();
            PositionMarkers();
        }

        private void PositionMarkers()
        {
            if (current == null || MarkerLayer.Children.Count == 0) return;
            Rect bounds = ImageBounds();
            if (bounds.IsEmpty) return;
            for (int i = 0; i < MarkerLayer.Children.Count; i++)
            {
                Button marker = (Button)MarkerLayer.Children[i];
                LocatedCode code = current.Codes[i];
                Canvas.SetLeft(marker, bounds.Left + code.X * bounds.Width - marker.Width / 2);
                Canvas.SetTop(marker, bounds.Top + code.Y * bounds.Height - marker.Height / 2);
            }
        }

        private void MarkerClick(object sender, RoutedEventArgs e)
        {
            SelectCode(MarkerLayer.Children.IndexOf((Button)sender));
        }

        private void StepCode(object sender, RoutedEventArgs e)
        {
            if (current == null) return;
            int count = current.Codes.Count;
            bool forward = sender == NextCode;
            int start = selectedIndex < 0 ? (forward ? 0 : count - 1) : (selectedIndex + (forward ? 1 : -1) + count) % count;
            SelectCode(start);
        }

        private void SelectCode(int index)
        {
            if (current == null || index < 0 || index >= current.Codes.Count) return;
            ClearDetails();
            selectedIndex = index;
            if (region.IsEmpty) originalIndex = index;
            if (current.Codes.Count > 1)
            {
                CodePosition.Text = (index + 1) + " / " + current.Codes.Count;
                for (int i = 0; i < MarkerLayer.Children.Count; i++)
                {
                    Button marker = (Button)MarkerLayer.Children[i];
                    marker.Tag = i == index ? "Selected" : null;
                    Panel.SetZIndex(marker, i == index ? 1 : 0);
                }
            }
            Result code = current.Codes[index].Code;
            Hint.Visibility = EmptyFields.Visibility = Visibility.Collapsed;
            FormatLabel.Text = FormatName(code);
            string raw = code.Text;
            copyText = BarcodeText.Visible(raw);
            RawText.Text = LayoutText(copyText, wrapMarks);
            RawText.ScrollToHome();
            CopyButton.IsEnabled = true;
            ShowTokens(raw);
            foreach (BarcodeField field in BarcodeText.Fields(raw))
            {
                Fields.Items.Add(new {
                    Number = (Fields.Items.Count + 1).ToString("D2"),
                    Value = field.Value.Length == 0 ? "{空段}" : LayoutText(field.Value, null),
                    Separator = field.Separator,
                    Meaning = field.Label == null ? String.Empty : field.Label.Meaning,
                    Description = field.Label == null ? null : field.Label.ToolTip
                });
            }
            if (Fields.Items.Count > 0) Fields.ScrollIntoView(Fields.Items[0]);
            FieldLabel.Text = "按控制符分行   ·   共 " + Fields.Items.Count + " 段";
            Status.Text = region.IsEmpty ? "已读取条码，颜色仅区分控制符类型。" :
                "已识别选区  ·  " + region.Width + " × " + region.Height + " px";
        }

        private void ShowTokens(string raw)
        {
            int start = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                ControlLabel label = BarcodeText.Label(c);
                if (label == null) continue;
                string token = label.Token;
                if (i > start) Highlighted.Inlines.Add(new Run(LayoutText(raw.Substring(start, i - start), null)));
                // 把标记作为一个完整单元换行，避免花括号被拆到下一行。
                Border badge = new Border();
                badge.Style = (Style)Resources["TokenBadge"];
                badge.Tag = token;
                badge.Margin = new Thickness(2, 0, 2, 0);
                badge.Child = new TextBlock { Text = token, FontSize = 15, LineHeight = 17 };
                badge.ToolTip = label.ToolTip;
                InlineUIContainer mark = new InlineUIContainer(badge);
                mark.BaselineAlignment = BaselineAlignment.Center;
                Highlighted.Inlines.Add(mark);
                start = i + 1;
            }
            if (start < raw.Length) Highlighted.Inlines.Add(new Run(LayoutText(raw.Substring(start), null)));
        }

        // WPF 优先在右括号、连字符和空格后断行。仅在显示层取消长标签中的优先断点，
        // 让行宽用完时自然折行。复制时只跳过这里记录的位置，保留原文自身的字符。
        private static string LayoutText(string text, List<int> marks)
        {
            if (marks != null) marks.Clear();
            StringBuilder result = null;
            const int longRun = 32;
            bool header = text.Length > 3 && text.StartsWith("[)>", StringComparison.Ordinal) && text[3] != '{';
            // 连续标签中可能夹有普通标点和空格，不能只按单个料号的长度判断。
            bool packed = header && text.Length >= longRun;
            // 空格两侧都插入零宽符会使 WPF 吞掉可见间距。用等长的不换行空格显示，
            // 选中复制仍按原偏移从 copyText 取普通空格。
            if (packed) text = text.Replace(' ', '\u00A0');
            int runStart = 0, runEnd = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (!packed && i >= runEnd)
                {
                    runStart = i;
                    runEnd = i + 1;
                    if (IsPartCharacter(text[i]))
                        while (runEnd < text.Length && IsPartCharacter(text[runEnd])) runEnd++;
                }
                bool longPart = runEnd - runStart >= longRun && i > runStart + 1 &&
                    Char.IsLetterOrDigit(text[i - 2]) && Char.IsLetterOrDigit(text[i]);
                bool hyphen = i > 0 && text[i - 1] == '-' && text[i] != '\u00A0' && (packed || longPart);
                if ((header && i == 2) || hyphen)
                {
                    if (result == null) result = new StringBuilder(text.Substring(0, i));
                    if (marks != null) marks.Add(result.Length);
                    result.Append('\uFEFF');
                }
                if (result != null) result.Append(text[i]);
            }
            return result == null ? text : result.ToString();
        }

        private static bool IsPartCharacter(char c)
        {
            return Char.IsLetterOrDigit(c) || c == '-' || c == '_';
        }

        private int CopyOffset(int displayOffset)
        {
            int offset = displayOffset;
            foreach (int mark in wrapMarks)
            {
                if (mark >= displayOffset) break;
                offset--;
            }
            return offset;
        }

        private void CopySelection(object sender, DataObjectCopyingEventArgs e)
        {
            if (wrapMarks.Count == 0) return;
            int start = CopyOffset(RawText.SelectionStart);
            int end = CopyOffset(RawText.SelectionStart + RawText.SelectionLength);
            if (start == end) { e.CancelCommand(); return; }
            string selected = copyText.Substring(start, end - start);
            e.DataObject.SetData(DataFormats.UnicodeText, selected);
            e.DataObject.SetData(DataFormats.Text, selected);
        }

        private static void WriteClipboardOnce(string text)
        {
            // 使用框架提供的零重试重载。只在用户点击时写入，不在后台延迟覆盖剪贴板。
            var data = new System.Windows.Forms.DataObject();
            data.SetText(text, System.Windows.Forms.TextDataFormat.UnicodeText);
            System.Windows.Forms.Clipboard.SetDataObject(data, true, 0, 0);
        }

        private void ResetCopyFeedback()
        {
            copyFeedback.Stop();
            CopyButton.Tag = null;
            CopyButton.Content = "复制文本";
            CopyButton.ToolTip = null;
        }

        private void CopyText(object sender, RoutedEventArgs e)
        {
            if (!CopyButton.IsEnabled || String.IsNullOrEmpty(copyText)) return;
            copyFeedback.Stop();
            try
            {
                writeClipboard(copyText);
                CopyButton.Tag = "Copied";
                CopyButton.Content = "已复制";
                CopyButton.ToolTip = null;
                Status.Text = "已复制含可见控制符的文本。";
                copyFeedback.Start();
            }
            catch (ExternalException error)
            {
                const int ClipboardCannotOpen = unchecked((int)0x800401D0);
                Status.Text = error.ErrorCode == ClipboardCannotOpen
                    ? "剪贴板可能被其他程序占用，请稍后点击“重试复制”。"
                    : "未能确认复制成功，请点击“重试复制”或选中文本按 Ctrl+C。";
                CopyButton.Tag = "Retry";
                CopyButton.Content = "重试复制";
                CopyButton.ToolTip = Status.Text;
            }
        }
    }
}
