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
            window = new MainWindow();
            Capture("empty");
            TextBox raw = Element<TextBox>("RawText");
            Open("bin/Tests/Samples/qr.png");
            if (raw.Text != "A{GS}{GS}B{GS}{RS}{EOT} {0x0D}{0x0A}") throw new Exception("完整文本：" + raw.Text);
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
            string[] tokens = { "{GS}", "{GS}", "{RS}", "{EOT}", "{0x0D}", "{0x0A}" };
            string[] values = { "A", "{空段}", "B{GS}", "{空段}", " ", "{空段}" };
            for (int index = 0; index < tokens.Length; index++)
            {
                object row = fields.Items[index];
                if ((string)row.GetType().GetProperty("Separator").GetValue(row, null) != tokens[index] ||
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
            Open("bin/Tests/Samples/matrix-gs.png");
            if (raw.Text != "[)>{RS}06{GS}1PDEMO{GS}Q10{GS}4LCN{GS}{EOT}") throw new Exception(raw.Text);
            Capture("preview");
            Open("bin/Tests/Samples/matrix-rs.jpg");
            if (fields.Items.Count != 6) throw new Exception("连续 RS、EOT 应各占一行");
            fields.ScrollIntoView(fields.Items[5]);
            window.Dispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            Capture("field-separators");
            CheckScrollBars();
            CheckMarkers();
            Open("bin/Tests/sideways.png");
            if (raw.Text != "PART-93A" || Element<TextBlock>("FormatLabel").Text != "Code 93")
                throw new Exception("竖向 Code 93 的码制或文本不正确");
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
