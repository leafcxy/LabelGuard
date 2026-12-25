using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LabelGuard;

class UiChecks
{
    static MainWindow window;
    static T Element<T>(string name) where T : class
    {
        T value = window.FindName(name) as T;
        if (value == null) throw new Exception(name);
        return value;
    }
    static void Open(string file)
    {
        typeof(MainWindow).GetMethod("LoadImage", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, new object[] { file });
        WaitForScan();
    }
    static void WaitForScan()
    {
        DateTime limit = DateTime.UtcNow.AddSeconds(15);
        while (!Element<Button>("OpenButton").IsEnabled)
        {
            if (DateTime.UtcNow > limit) throw new Exception("读取超时");
            window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            System.Threading.Thread.Sleep(10);
        }
    }
    static void Capture(string name)
    {
        Capture(name, 1080, 680);
    }
    static void Capture(string name, int width, int height)
    {
        FrameworkElement root = (FrameworkElement)window.Content;
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        RenderTargetBitmap shot = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        shot.Render(root);
        PngBitmapEncoder png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(shot));
        using (Stream s = File.Create("bin/Tests/" + name + ".png")) png.Save(s);
    }
    static ScrollBar VerticalBar(DependencyObject parent)
    {
        ScrollBar bar = parent as ScrollBar;
        if (bar != null && bar.Orientation == Orientation.Vertical) return bar;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            bar = VerticalBar(VisualTreeHelper.GetChild(parent, i));
            if (bar != null) return bar;
        }
        return null;
    }

    static void CheckContinuousLabel(TextBox raw, ListBox fields)
    {
        const string expected = "[)>06KXX4K1PDEMO_P_600S_FE1PDEMO_P_600S_FEQ104S1234510D19031T100521544LCN";
        TextBlock highlighted = Element<TextBlock>("Highlighted");
        // ActualHeight 包含滚动区的剩余空间，用实际文本所需高度判断是否多了一行。
        if (fields.Items.Count != 1 || highlighted.DesiredSize.Height > 2 * highlighted.LineHeight + 1)
            throw new Exception("continuous: header wrapped onto its own line, height=" + highlighted.DesiredSize.Height);
        object row = fields.Items[0];
        string field = (string)row.GetType().GetProperty("Value").GetValue(row, null);
        if (raw.Text != field || ((Run)highlighted.Inlines.FirstInline).Text != field)
            throw new Exception("三个显示区的连续文本不一致");
        string copy = (string)typeof(MainWindow).GetField("copyText", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
        if (copy != expected) throw new Exception("按钮复制内容不应包含排版字符");
        // 直接验证 WPF 即将发送到剪贴板的数据，不覆盖使用者的系统剪贴板。
        CheckSelection(raw, 0, raw.Text.Length, expected);
        int pos = raw.Text.IndexOf('>');
        CheckSelection(raw, 1, pos + 2, ")>06");
        CheckSelection(raw, pos, 3, ">06");
        CheckSelection(raw, 0, 2, "[)");
        CheckCopyFeedback(expected);
        Console.WriteLine("PASS: continuous label wrapping and selection copy");
    }

    static void CheckPartNumberWrap(TextBox raw, ListBox fields)
    {
        const string expected = "[)>06K12345674K1P2000-ABC-ND1PABCQ1004S12345610D20011T123456784LTH";
        Open("bin/Tests/hyphenated.png");
        Capture("part-number", 1064, 690);
        TextBlock display = Element<TextBlock>("Highlighted");
        if (fields.Items.Count != 1 || display.DesiredSize.Height > display.LineHeight + 1)
            throw new Exception("part number: premature break at hyphen");
        object row = fields.Items[0];
        if ((string)row.GetType().GetProperty("Value").GetValue(row, null) != raw.Text ||
            ((Run)display.Inlines.FirstInline).Text != raw.Text) throw new Exception("三个区域料号排版不一致");
        Capture("part-number-small", 784, 520);
        if (display.DesiredSize.Height > 2 * display.LineHeight + 1) throw new Exception("窄窗口意外多换行");
        CheckSelection(raw, 0, raw.Text.Length, expected);
        int start = raw.Text.IndexOf("2000", StringComparison.Ordinal);
        int end = raw.Text.IndexOf("ND1P", StringComparison.Ordinal);
        CheckSelection(raw, start, end + 2 - start, "2000-ABC-ND");
        CheckSelection(raw, end, 4, "ND1P");
        CheckSelection(raw, 0, end, expected.Substring(0, expected.IndexOf("ND1P", StringComparison.Ordinal)));
        Click(Element<Button>("CopyButton"));
        if (copied != expected) throw new Exception("复制料号时改变了内容");
        Console.WriteLine("PASS: hyphenated label, resize and selection copy");
    }

    static void CheckPackedLabel(TextBox raw, ListBox fields, string sample, string expected)
    {
        Open("bin/Tests/" + sample + ".png");
        Capture(sample + "-layout", 1064, 690);
        TextBlock display = Element<TextBlock>("Highlighted");
        if (fields.Items.Count != 1 || display.Inlines.Count != 1) throw new Exception("普通 @ 或空格被当作控制符");
        object row = fields.Items[0];
        if ((string)row.GetType().GetProperty("Value").GetValue(row, null) != raw.Text ||
            ((Run)display.Inlines.FirstInline).Text != raw.Text) throw new Exception("长串的三个显示区排版不一致");
        // 在实际挂载的 WPF 文本框里，以等长普通字母串作为满行宽度基准。
        Window host = new Window { Opacity = 0, ShowActivated = false, ShowInTaskbar = false, Width = 620, Height = 240 };
        TextBox probe = new TextBox { FontFamily = raw.FontFamily, FontSize = raw.FontSize, TextWrapping = raw.TextWrapping };
        host.Content = probe;
        host.Show();
        try
        {
            foreach (int width in new int[] { 336, 386, 540, 572 })
            {
                probe.Width = width;
                probe.Text = new string('A', expected.Length);
                host.UpdateLayout();
                int capacity = probe.GetLineLength(0);
                probe.Text = raw.Text;
                host.UpdateLayout();
                if (capacity < 1 || probe.LineCount < 2) throw new Exception("未测到文本换行");
                int gap = probe.Text.IndexOfAny(new char[] { ' ', '\u00A0' });
                double advance = probe.GetRectFromCharacterIndex(1).X - probe.GetRectFromCharacterIndex(0).X;
                if (gap < 0 || probe.GetRectFromCharacterIndex(gap + 1).X - probe.GetRectFromCharacterIndex(gap).X < advance * 0.9)
                    throw new Exception(sample + " missing visible space");
                for (int i = 0; i < probe.LineCount - 1; i++)
                {
                    int used = probe.GetLineText(i).Replace("\uFEFF", "").Length;
                    if (used < capacity - 1) throw new Exception(sample + " premature wrap: " + used + "/" + capacity);
                }
            }
        }
        finally { host.Close(); }
        CheckSelection(raw, 0, raw.Text.Length, expected);
        int space = raw.Text.IndexOfAny(new char[] { ' ', '\u00A0' });
        CheckSelection(raw, space, 1, " ");
        int start = raw.Text.IndexOf("1K", StringComparison.Ordinal);
        int end = raw.Text.IndexOf("@K", StringComparison.Ordinal);
        CheckSelection(raw, start, end - start, expected.Substring(expected.IndexOf("1K", StringComparison.Ordinal),
            expected.IndexOf("@K", StringComparison.Ordinal) - expected.IndexOf("1K", StringComparison.Ordinal)));
        Click(Element<Button>("CopyButton"));
        if (copied != expected) throw new Exception("带空格的条码复制后内容有变化");
        Console.WriteLine("PASS: " + sample + " wrapping, literal @ and exact copy");
    }

    static void CheckSelection(TextBox raw, int start, int length, string expected)
    {
        raw.Select(start, length);
        DataObject data = new DataObject(DataFormats.UnicodeText, raw.SelectedText);
        raw.RaiseEvent(new DataObjectCopyingEventArgs(data, false));
        if ((string)data.GetData(DataFormats.UnicodeText) != expected || (string)data.GetData(DataFormats.Text) != expected)
            throw new Exception("选中复制内容错误：" + expected);
    }

    static int writes;
    static int clipboardError;
    static string copied;

    // 只模拟系统写入边界，不读取或覆盖测试机器的真实剪贴板。
    static void RecordWrite(string text)
    {
        writes++;
        if (clipboardError != 0) throw new System.Runtime.InteropServices.ExternalException("clipboard", clipboardError);
        copied = text;
    }

    static void WaitForFeedback()
    {
        DispatcherFrame frame = new DispatcherFrame();
        DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1750) };
        timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static void CheckCopyFeedback(string expected)
    {
        Button button = Element<Button>("CopyButton");
        TextBlock status = Element<TextBlock>("Status");
        clipboardError = unchecked((int)0x800401D0);
        Click(button);
        Capture("copy-busy");
        WaitForFeedback();
        if (writes != 1 || !button.IsEnabled || (string)button.Content != "重试复制" || !status.Text.Contains("占用"))
            throw new Exception("占用时应保留重试入口，不自动重试");
        clipboardError = 0;
        Click(button);
        Capture("copy-success");
        if (writes != 2 || copied != expected || (string)button.Content != "已复制") throw new Exception("手动重试结果错误");
        WaitForFeedback();
        if (writes != 2 || (string)button.Content != "复制文本") throw new Exception("成功状态没有按时还原");
        clipboardError = unchecked((int)0x80004005);
        Click(button);
        if (writes != 3 || status.Text.Contains("占用") || (string)button.Content != "重试复制") throw new Exception("写入失败分类错误");
        Capture("copy-failure-small", 784, 520);
        clipboardError = 0;
        Open("bin/Tests/Samples/matrix-rs.jpg");
        if ((string)button.Content != "复制文本" || writes != 3) throw new Exception("换图后仍保留旧复制状态");
        Click(button);
        if (copied != "[)>{RS}06{GS}1PDEMO{GS}Q10{GS}4LCN{RS}{EOT}") throw new Exception("复制时控制符内容改变");
        Capture("copy-label");
        Console.WriteLine("PASS: manual clipboard retry, feedback and text");
    }

    static void CheckScrollBars()
    {
        Open("bin/Tests/long-label.png");
        Capture("scrollbars");
        foreach (string name in new string[] { "Fields", "TokenScroll", "RawText" })
        {
            ScrollBar bar = VerticalBar(Element<FrameworkElement>(name));
            if (bar != null) Console.WriteLine("{0}: {1} width={2}, actual={3}, max={4}, track={5}", name, bar.Name, bar.Width, bar.ActualWidth, bar.Maximum, bar.Track);
            if (bar == null || bar.Maximum <= 0 || bar.ActualWidth != 16 || bar.Track == null ||
                bar.Track.Thumb.Template.FindName("Grip", bar.Track.Thumb) == null)
                throw new Exception(name + " 未显示统一滚动条");
            ScrollBar.PageDownCommand.Execute(null, bar.Track.IncreaseRepeatButton);
            window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            ((FrameworkElement)window.Content).UpdateLayout();
            if (bar.Value <= 0) throw new Exception(name + " 无法向下翻页");
        }
    }

    static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    static void DragRegion(double x1, double y1, double x2, double y2)
    {
        Click(Element<Button>("RegionButton"));
        Image preview = Element<Image>("Preview");
        Canvas layer = Element<Canvas>("MarkerLayer");
        Point start = preview.TranslatePoint(new Point(x1 * preview.ActualWidth, y1 * preview.ActualHeight), layer);
        Point end = preview.TranslatePoint(new Point(x2 * preview.ActualWidth, y2 * preview.ActualHeight), layer);
        typeof(MainWindow).GetMethod("FinishSelection", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(window, new object[] { start, end });
        WaitForScan();
        ((FrameworkElement)window.Content).UpdateLayout();
    }

    static void CheckRegions()
    {
        Open("bin/Tests/Samples/four-qr.png");
        Capture("before-region");
        Canvas layer = Element<Canvas>("MarkerLayer");
        Button select = Element<Button>("RegionButton"), reset = Element<Button>("RestoreButton");
        TextBox text = Element<TextBox>("RawText");
        Click((Button)layer.Children[0]);
        Click(select);
        Click(select);
        if (text.Text != "DEMO-001" || layer.Children.Count != 4) throw new Exception("取消框选破坏已有结果");
        DragRegion(0.4, 0.4, 0.401, 0.401);
        if (text.Text != "DEMO-001" || reset.IsEnabled) throw new Exception("误点不应改变结果");
        DragRegion(0.75, 0.98, 0.25, -0.1);
        Capture("region-pair", 810, 530);
        if (layer.Children.Count != 2 || text.Text != "" || !reset.IsEnabled || Element<Button>("CopyButton").IsEnabled)
            throw new Exception("反向拖动或选区内多码显示错误");
        Image preview = Element<Image>("Preview");
        for (int i = 0; i < 2; i++)
        {
            Button button = (Button)layer.Children[i];
            Point p = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), preview);
            if (Math.Abs(p.X / preview.ActualWidth - (0.375 + 0.25 * i)) > 0.02 || Math.Abs(p.Y / preview.ActualHeight - 0.5) > 0.05)
                throw new Exception("选区绿点在窗口缩放后偏移");
        }
        Click((Button)layer.Children[1]);
        if (text.Text != "DEMO-001") throw new Exception("无法点选局部条码");
        DragRegion(0.01, 0.01, 0.08, 0.15);
        if (text.Text != "" || layer.Children.Count != 0 || !select.IsEnabled || !reset.IsEnabled)
            throw new Exception("空选区未清除结果或不能重试");
        Click(reset);
        Capture("restored");
        if (layer.Children.Count != 4 || reset.IsEnabled || Element<Border>("SelectionFrame").Visibility != Visibility.Collapsed)
            throw new Exception("恢复整图失败");
        DragRegion(0.75, 0.01, 1.10, 1.05);
        if (text.Text != "DEMO-001" || !reset.IsEnabled) throw new Exception("越界裁切失败");
        Open("bin/Tests/Samples/plain.png");
        if (reset.IsEnabled || text.Text != "123456" || Element<Border>("SelectionFrame").Visibility != Visibility.Collapsed)
            throw new Exception("换图后残留旧选区");
        Console.WriteLine("PASS: region selection and restore");
    }

    static void CheckMarkers()
    {
        Open("bin/Tests/three-qr.png");
        Canvas trio = Element<Canvas>("MarkerLayer");
        if (trio.Children.Count != 3) throw new Exception("多标签截图应显示三个绿点");
        string[] expected = { "012345 DEMO-001-A PART-0001 SERIAL-001",
            "012345 DEMO-002-B PART-0001 SERIAL-001", "PART-0001 SERIAL-001" };
        for (int i = 0; i < expected.Length; i++)
        {
            Click((Button)trio.Children[i]);
            if (Element<TextBox>("RawText").Text != expected[i]) throw new Exception("绿点与条码文本不匹配");
        }
        Open("bin/Tests/Samples/four-qr.png");
        Capture("four-qr");
        Canvas layer = Element<Canvas>("MarkerLayer");
        TextBox raw = Element<TextBox>("RawText");
        Button copy = Element<Button>("CopyButton");
        if (layer.Children.Count != 4 || copy.IsEnabled || raw.Text.Length != 0 || Element<ListBox>("Fields").Items.Count != 0)
            throw new Exception("重复码数量或初始选择状态异常");
        FrameworkElement root = (FrameworkElement)window.Content;
        foreach (Size size in new Size[] { new Size(800, 540), new Size(1200, 760) })
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            Image preview = Element<Image>("Preview");
            for (int i = 0; i < 4; i++)
            {
                Button marker = (Button)layer.Children[i];
                Point center = marker.TranslatePoint(new Point(marker.ActualWidth / 2, marker.ActualHeight / 2), preview);
                if (Math.Abs(center.X / preview.ActualWidth - (i + 0.5) / 4) > 0.02 || Math.Abs(center.Y / preview.ActualHeight - 0.5) > 0.05)
                    throw new Exception("缩放后标记偏移");
            }
        }
        Click((Button)layer.Children[2]);
        if (raw.Text != "DEMO-001" || !copy.IsEnabled) throw new Exception("点选同码失败");
        Open("bin/Tests/Samples/mixed.png");
        if (raw.Text != "" || copy.IsEnabled || layer.Children.Count != 4) throw new Exception("换图未重置");
        Click((Button)layer.Children[1]);
        if (raw.Text != "[)>{RS}06{GS}1PDEMO{GS}Q10{GS}4LCN{GS}{EOT}") throw new Exception("未显示目标矩阵码");
        Capture("multiple-selected");
        Click(Element<Button>("NextCode"));
        if (raw.Text != "C1234" || Element<TextBlock>("FormatLabel").Text != "Code 128") throw new Exception("切换码制失败");
        if (Element<ListBox>("Fields").Items.Count != 1 || Element<TextBlock>("FieldLabel").Text != "按控制符分行   ·   共 1 段")
            throw new Exception("无控制符时应显示完整的一行");
        Click((Button)layer.Children[3]);
        if (raw.Text != "LAST{GS}Q18" || Element<ListBox>("Fields").Items.Count != 2) throw new Exception("切换后字段错误");
        Click(Element<Button>("NextCode"));
        if (raw.Text != "FIRST") throw new Exception("循环到首个条码失败");
        Click(Element<Button>("PreviousCode"));
        if (raw.Text != "LAST{GS}Q18") throw new Exception("向前切换失败");
        Open("bin/Tests/Samples/plain.png");
        if (layer.Children.Count != 0 || raw.Text != "123456" || !copy.IsEnabled) throw new Exception("单码状态恢复失败");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e) { Console.Error.WriteLine(e.ExceptionObject); };
            Application app = new App();
            Assembly program = typeof(App).Assembly;
            foreach (string name in new string[] { "LabelGuard.zxing.dll", "LabelGuard.LICENSE-ZXing.txt" })
            {
                using (Stream stream = program.GetManifestResourceStream(name))
                    if (stream == null || stream.Length == 0) throw new Exception("Missing resource: " + name);
            }
            // 离屏测试没有 Application.Run，手动提供正常窗口线程的同步上下文。
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            ConstructorInfo testWindow = typeof(MainWindow).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic,
                null, new Type[] { typeof(Action<string>) }, null);
            if (testWindow == null) throw new Exception("Missing isolated clipboard writer");
            window = (MainWindow)testWindow.Invoke(new object[] { new Action<string>(RecordWrite) });
            Capture("empty");
            TextBox raw = Element<TextBox>("RawText");
            Open("bin/Tests/Samples/qr.png");
            if (raw.Text != "A{GS}{GS}B{GS}{RS}{EOT} {CR}{LF}") throw new Exception("完整文本：" + raw.Text);
            int embedded = 0;
            foreach (Assembly dependency in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (dependency.GetName().Name != "zxing") continue;
                if (!String.IsNullOrEmpty(dependency.Location)) throw new Exception("ZXing loaded from disk");
                embedded++;
            }
            if (embedded != 1) throw new Exception("Expected one embedded ZXing assembly");
            Console.WriteLine("PASS: embedded ZXing");
            ListBox fields = Element<ListBox>("Fields");
            if (fields.Items.Count != 6 || Element<TextBlock>("FieldLabel").Text != "按控制符分行   ·   共 6 段")
                throw new Exception("混合控制符分行错误");
            string[] tokens = { "{GS}", "{GS}", "{RS}", "{EOT}", "{CR}", "{LF}" };
            string[] meanings = { "组分隔符", "组分隔符", "记录分隔符", "传输结束符", "回车", "换行" };
            string[] values = { "A", "{空段}", "B{GS}", "{空段}", " ", "{空段}" };
            for (int index = 0; index < tokens.Length; index++)
            {
                object row = fields.Items[index];
                if ((string)row.GetType().GetProperty("Meaning").GetValue(row, null) != meanings[index] ||
                    (string)row.GetType().GetProperty("Separator").GetValue(row, null) != tokens[index] ||
                    (string)row.GetType().GetProperty("Value").GetValue(row, null) != values[index])
                    throw new Exception("行末标记或原文错误：" + index);
            }
            int highlighted = 0;
            foreach (Inline item in Element<TextBlock>("Highlighted").Inlines)
            {
                InlineUIContainer container = item as InlineUIContainer;
                if (container == null) continue;
                Border badge = (Border)container.Child;
                if (((TextBlock)badge.Child).Text == "{GS}" && badge.Background == window.Resources["GSPaper"]) highlighted++;
            }
            if (highlighted != 2) throw new Exception("分隔符高亮");
            Capture("control-meanings");
            Open("bin/Tests/json-lf.png");
            const string jsonText = "{\"miu_id\":\"123456789012345\"}{LF}";
            if (raw.Text != jsonText || fields.Items.Count != 1) throw new Exception("末尾换行显示错误");
            var lf = (InlineUIContainer)Element<TextBlock>("Highlighted").Inlines.LastInline;
            string tip = (string)((Border)lf.Child).ToolTip;
            if (!tip.Contains("换行") || !tip.Contains("Line Feed") || !tip.Contains("ASCII 10") || !tip.Contains("0x0A"))
                throw new Exception("换行符悬停说明不完整");
            Capture("json-lf-preview");
            Capture("json-lf-small", 784, 520);
            Console.WriteLine("PASS: control names, meanings and LF tooltip");
            Open("bin/Tests/Samples/matrix-gs.png");
            if (raw.Text != "[)>{RS}06{GS}1PDEMO{GS}Q10{GS}4LCN{GS}{EOT}") throw new Exception(raw.Text);
            Capture("preview");
            Open("bin/Tests/Samples/matrix-rs.jpg");
            if (fields.Items.Count != 6) throw new Exception("连续 RS、EOT 应各占一行");
            fields.ScrollIntoView(fields.Items[5]);
            window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            Capture("field-separators");
            CheckScrollBars();
            Open("bin/Tests/continuous.png");
            Capture("continuous-layout");
            CheckContinuousLabel(raw, fields);
            CheckPartNumberWrap(raw, fields);
            CheckPackedLabel(raw, fields, "spaced", "[)>@06@1KDEMO- 1@K1234567@4K1@1PDEMO1463@4LCN@PDEMO1463@8SABC-DEF-XX-20250101-0001@Q15@10D0101@1T0000000@STZS0000001@STZS0000002@STZS0000003@STZS0000004@@");
            CheckPackedLabel(raw, fields, "padded", "[)>@06@1KABC#ZZZ000111 @K101010101@4K1@1PAB-XYZ_ZZZ500-24-NN-YYY@4LCN@PZ00000A@8SABC-DEF-XX-20250101-0001@Q8@10D2020@1T00112233@@");
            CheckMarkers();
            CheckRegions();
            Open("bin/Tests/perspective-qr.png");
            Capture("perspective-qr-full");
            if (raw.Text != "2075D030042" || Element<TextBlock>("FormatLabel").Text != "QR Code")
                throw new Exception("斜拍 QR 整图内容或码制异常");
            DragRegion(0.87, 0.66, 0.57, 0.29);
            if (raw.Text != "2075D030042" || !Element<Button>("RestoreButton").IsEnabled)
                throw new Exception("反向框选斜拍 QR 失败");
            Click(Element<Button>("RestoreButton"));
            if (raw.Text != "2075D030042") throw new Exception("斜拍 QR 恢复整图失败");
            Console.WriteLine("PASS: perspective QR full, region and restore");
            Open("bin/Tests/screen-matrix.png");
            Capture("screen-full");
            string screenText = raw.Text;
            if (screenText != "[)>{RS}06{GS}1PDEMO+ABCD-EFGH-XX{GS}Q12{GS}10D2450{GS}1T12345678{GS}4LXX{RS}{EOT}")
                throw new Exception("模拟屏摄整图未正确解码");
            DragRegion(0.20, 0.56, 0.48, 0.76);
            if (raw.Text != screenText || !Element<Button>("RestoreButton").IsEnabled)
                throw new Exception("模拟屏摄选区识别异常");
            Click(Element<Button>("RestoreButton"));
            if (raw.Text != screenText) throw new Exception("屏摄图恢复整图失败");
            Console.WriteLine("PASS: screen photo full, crop and restore");
            Open("bin/Tests/sideways.png");
            if (raw.Text != "PART-93A" || Element<TextBlock>("FormatLabel").Text != "Code 93")
                throw new Exception("竖向 Code 93 的码制或文本不正确");
            if (args.Length == 6)
            {
                Open(args[0]);
                Capture("region-before");
                if (!Element<Button>("RegionButton").IsEnabled) throw new Exception("无结果时不能框选");
                DragRegion(Double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture),
                    Double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture),
                    Double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture),
                    Double.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture));
                if (raw.Text != args[5]) throw new Exception("选区与裁切图解码结果不一致：" + raw.Text);
                Capture("region-after");
                Capture("region-compact", 784, 520);
                Console.WriteLine("PASS: original photo region");
            }
            if (args.Length == 1)
            {
                Open(args[0]);
                Canvas markers = Element<Canvas>("MarkerLayer");
                if (markers.Children.Count > 1)
                {
                    Capture("photo-markers");
                    for (int i = 0; i < markers.Children.Count; i++)
                    {
                        Click((Button)markers.Children[i]);
                        if (String.IsNullOrEmpty(raw.Text)) throw new Exception("点击绿点未显示条码内容");
                    }
                }
                if (String.IsNullOrEmpty(raw.Text)) throw new Exception("实图预览未读取到内容");
                fields.SelectedIndex = Math.Min(3, fields.Items.Count - 1);
                Capture("dark-label");
                Capture("dark-compact", 784, 520);
            }
            Open("bin/Tests/blank.png");
            if (raw.Text != "" || Element<ListBox>("Fields").Items.Count != 0 || Element<Button>("CopyButton").IsEnabled)
                throw new Exception("未清除旧数据");
            window.Close();
            app.Shutdown();
            Console.WriteLine("PASS: WPF");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
