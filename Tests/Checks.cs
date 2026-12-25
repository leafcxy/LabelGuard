using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using LabelGuard;
using ZXing;

internal static class Checks
{
    static int count;
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        count++;
    }

    static void RoundTrip(string file, ImageFormat imageFormat, BarcodeFormat format, string data, string expected)
    {
        BarcodeWriter writer = new BarcodeWriter();
        writer.Format = format;
        writer.Options.Width = 560;
        writer.Options.Height = format == BarcodeFormat.CODE_128 ? 160 : 560;
        using (Bitmap barcode = writer.Write(data)) barcode.Save(file, imageFormat);
        ScanImage result = ImageReader.Read(file);
        Check(result.Codes.Count == 1 && result.Code.BarcodeFormat == format, file + " count=" + result.Codes.Count);
        Check(result.Code.Text == expected, file + ": " + BarcodeText.Visible(result.Code.Text));
        Check(result.Preview.IsFrozen, "冻结预览");
        using (FileStream locked = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            bool busy = false;
            try { ImageReader.Read(file); }
            catch (IOException) { busy = true; }
            Check(busy, "读取后能独占，独占时不可读");
        }
        using (Bitmap copy = ImageReader.ToBitmap(result.Preview))
        {
            Check(ImageReader.Decode(copy).Text == expected, "预览反转为独立位图");
        }
    }

    static void TestStrip(string file, BarcodeFormat[] formats, string[] values)
    {
        const int size = 196;
        using (Bitmap sheet = new Bitmap(size * values.Length, size + 32))
        using (Graphics g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.White);
            for (int i = 0; i < values.Length; i++)
            {
                BarcodeWriter writer = new BarcodeWriter();
                writer.Format = formats[i];
                writer.Options.Width = 160;
                writer.Options.Height = formats[i] == BarcodeFormat.CODE_128 ? 80 : 160;
                using (Bitmap part = writer.Write(values[i]))
                    g.DrawImageUnscaled(part, size * i + (size - part.Width) / 2, (sheet.Height - part.Height) / 2);
            }
            sheet.Save(file, ImageFormat.Png);
        }
        ScanImage scan = ImageReader.Read(file);
        Check(scan.Codes.Count == values.Length, file + " count: " + scan.Codes.Count);
        for (int i = 0; i < values.Length; i++)
        {
            LocatedCode item = scan.Codes[i];
            Check(item.Code.BarcodeFormat == formats[i] && item.Code.Text == values[i], file + " #" + i);
            Check(Math.Abs(item.X * values.Length - i - 0.5) < 0.1 && Math.Abs(item.Y - 0.5) < 0.1, file + " position " + i);
        }
    }

    // 带红框的偏心小码：正向解码失败，旧的中心分区又会裁掉左边缘。
    static void TestFramedMatrix()
    {
        string value = "[)>\u001e06\u001dK1234567\u001d4K1\u001dPDEMO-123456-ND\u001d1PDEMO600S\u001dQ18\u001d4S123456\u001d10D2647\u001d1T12345678\u001d4LTH\u001d\u0004";
        BarcodeWriter writer = new BarcodeWriter();
        writer.Format = BarcodeFormat.DATA_MATRIX;
        writer.Options.Width = writer.Options.Height = 360;
        using (Bitmap part = writer.Write(value))
        using (Bitmap sheet = new Bitmap(233, 167))
        {
            using (Graphics g = Graphics.FromImage(sheet))
            using (Pen pen = new Pen(Color.Red, 5))
            {
                g.Clear(Color.White);
                g.DrawLine(Pens.Black, 0, 24, 232, 24);
                g.DrawLine(Pens.Black, 0, 126, 232, 126);
                g.DrawImage(part, 65, 35, 85, 85);
                g.DrawRectangle(pen, 58, 28, 99, 99);
                g.DrawLine(pen, 157, 85, 232, 0);
            }
            double x = 107, y = 77;
            for (int turn = 0; turn < 4; turn++)
            {
                var codes = CodeLocator.Find(sheet);
                Check(codes.Count == 1, "framed matrix turn=" + turn + " count=" + codes.Count);
                Check(codes[0].Code.Text == value, "带框小图控制符保真");
                Check(Math.Abs(codes[0].X * sheet.Width - x) < 3 && Math.Abs(codes[0].Y * sheet.Height - y) < 3,
                    "带框小图旋转后的定位");
                double oldX = x;
                x = sheet.Height - 1 - y;
                y = oldX;
                sheet.RotateFlip(RotateFlipType.Rotate90FlipNone);
            }
        }
    }

    // 模拟手机拍摄：深色背景、偏离九宫格中心的小贴纸、金属上的浅色反码。
    static void TestPhotoMatrix()
    {
        string[] values = { "PART\u001dDEMO\u001e\u0004", "MODULE-0123456789" };
        Point[] centers = { new Point(170, 215), new Point(723, 461) };
        string path = "bin/Tests/photo.jpg";
        using (Bitmap photo = new Bitmap(960, 640))
        using (Graphics g = Graphics.FromImage(photo))
        {
            g.Clear(Color.FromArgb(32, 68, 51));
            for (int i = 0; i < centers.Length; i++)
            {
                int x = centers[i].X, y = centers[i].Y;
                int background = i == 0 ? 170 : 80, ink = i == 0 ? 30 : 155;
                using (Brush surface = new SolidBrush(Color.FromArgb(background, background, background)))
                using (Brush mark = new SolidBrush(Color.FromArgb(ink, ink, ink)))
                {
                    g.FillRectangle(surface, x - 70, y - 74, 140, 148);
                    var cells = new MultiFormatWriter().encode(values[i], BarcodeFormat.DATA_MATRIX, 0, 0);
                    for (int row = 0; row < cells.Height; row++)
                    for (int col = 0; col < cells.Width; col++)
                        if (cells[col, row]) g.FillRectangle(mark, x + 4 * col - 2 * cells.Width, y + 4 * row - 2 * cells.Height, 4, 4);
                }
            }
            photo.Save(path, ImageFormat.Jpeg);
        }
        var codes = ImageReader.Read(path).Codes;
        Check(codes.Count == 2, "photo: expected 2, got " + codes.Count);
        for (int i = 0; i < centers.Length; i++)
        {
            Check(codes[i].Code.Text == values[i], "照片中的条码内容与控制符");
            Check(Math.Abs(codes[i].X * 960 - centers[i].X) < 4 && Math.Abs(codes[i].Y * 640 - centers[i].Y) < 4,
                "小码绿点位置");
        }
    }

    // 细印刷线经过纵向运动模糊，单格黑线比连续黑块更浅。
    static void TestBlurredQr()
    {
        const string data = "123456 ABCDE12345 ABCDE67890 SAMPLE001";
        const int pitch = 5, exposure = 7;
        var cells = new MultiFormatWriter().encode(data, BarcodeFormat.QR_CODE, 0, 0);
        int side = cells.Width * pitch;
        using (Bitmap blurred = new Bitmap(side, side))
        using (Bitmap photo = new Bitmap(520, 880))
        {
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int ink = 0;
                for (int k = 0; k < exposure; k++)
                {
                    int sample = y + k - exposure / 2;
                    if (sample >= 0 && sample < side && sample % pitch < 3 && cells[x / pitch, sample / pitch]) ink++;
                }
                int gray = 200 - 175 * ink / exposure;
                blurred.SetPixel(x, y, Color.FromArgb(gray, gray, gray));
            }
            using (Graphics g = Graphics.FromImage(photo))
            {
                g.Clear(Color.FromArgb(25, 25, 25));
                g.FillRectangle(Brushes.Silver, 80, 70, 350, 690);
                g.DrawImageUnscaled(blurred, 230, 461);
            }
            var hits = CodeLocator.Find(photo);
            Check(hits.Count == 1, "blurred QR: expected 1, got " + hits.Count);
            Check(hits[0].Code.BarcodeFormat == BarcodeFormat.QR_CODE && hits[0].Code.Text == data, "模糊 QR 原文");
            Check(Math.Abs(hits[0].X * photo.Width - 230 - side / 2.0) < 3 &&
                Math.Abs(hits[0].Y * photo.Height - 461 - side / 2.0) < 3, "模糊 QR 绿点位置");
        }
    }

    static void TestSidewaysLinear()
    {
        const string value = "PART-93A";
        BarcodeWriter writer = new BarcodeWriter();
        writer.Format = BarcodeFormat.CODE_93;
        writer.Options.Width = 416;
        writer.Options.Height = 90;
        writer.Options.PureBarcode = true;
        using (Bitmap bars = writer.Write(value))
        using (Bitmap photo = new Bitmap(640, 840))
        {
            bars.RotateFlip(RotateFlipType.Rotate90FlipNone);
            using (Graphics g = Graphics.FromImage(photo))
            {
                g.Clear(Color.White);
                g.DrawImageUnscaled(bars, 115, 270);
            }
            photo.Save("bin/Tests/sideways.png", ImageFormat.Png);
            var codes = CodeLocator.Find(photo);
            Check(codes.Count == 1 && codes[0].Code.BarcodeFormat == BarcodeFormat.CODE_93, "sideways Code 93: " + codes.Count);
            Check(codes[0].Code.Text == value, "Code 93 文本");
            Check(Math.Abs(codes[0].X * photo.Width - 160) <= 46 && Math.Abs(codes[0].Y * photo.Height - 478) < 10, "竖排一维码定位");
        }
    }

    static void TestDiagonalLinear(BarcodeFormat format, float angle)
    {
        BarcodeWriter writer = new BarcodeWriter();
        writer.Format = format;
        writer.Options.Width = 460;
        writer.Options.Height = 65;
        writer.Options.PureBarcode = true;
        string data = format == BarcodeFormat.CODE_128 ? "AB\u00f1123456" : "PART-93A";
        using (Bitmap bars = writer.Write(data))
        using (Bitmap photo = new Bitmap(690, 770))
        {
            using (Graphics g = Graphics.FromImage(photo))
            {
                g.Clear(Color.FromArgb(40, 40, 40));
                g.TranslateTransform(308, 411);
                g.RotateTransform(angle);
                g.FillRectangle(Brushes.White, -260, -70, 520, 140);
                g.DrawImage(bars, -230, -32, 460, 65);
            }
            var codes = CodeLocator.Find(photo);
            Check(codes.Count == 1, "diagonal " + format + " count=" + codes.Count);
            Check(codes[0].Code.BarcodeFormat == format && codes[0].Code.Text == data.Replace('\u00f1', '\u001d'), "斜向一维码内容及 FNC1");
            Check(Math.Abs(codes[0].X * 690 - 308) < 36 && Math.Abs(codes[0].Y * 770 - 411) < 36, "斜向一维码位置");
        }
    }

    static void TestTiltedMatrix()
    {
        foreach (string value in new string[] { "ABC123456789", "123456789A1234567" })
            TestMatrixAngles(value);
    }

    static void TestMatrixAngles(string value)
    {
        BarcodeWriter writer = new BarcodeWriter();
        writer.Format = BarcodeFormat.DATA_MATRIX;
        writer.Options.Width = writer.Options.Height = 96;
        using (Bitmap part = writer.Write(value))
        foreach (float angle in new float[] { 5, -9, 96 })
        using (Bitmap photo = new Bitmap(720, 960))
        {
            using (Graphics g = Graphics.FromImage(photo))
            {
                g.Clear(Color.FromArgb(75, 92, 110));
                g.TranslateTransform(282, 660);
                g.RotateTransform(angle);
                g.FillRectangle(Brushes.White, -112, -74, 224, 148);
                g.DrawImage(part, -48, -48, 96, 96);
                for (int i = 0; i < 10; i++) g.FillRectangle(Brushes.Black, -66, -45 + 9 * i, 12, 5);
            }
            var hits = CodeLocator.Find(photo);
            Check(hits.Count == 1, "tilted matrix " + angle + ": " + hits.Count);
            Check(hits[0].Code.Text == value && hits[0].Code.BarcodeFormat == BarcodeFormat.DATA_MATRIX, "倾斜矩阵码内容");
            Check(Math.Abs(hits[0].X * 720 - 282) < 5 && Math.Abs(hits[0].Y * 960 - 660) < 5, "纠偏后标记位置");
        }
    }

    // 模拟大截图里三枚大小不一的 QR，标签外框使按整行留白分区不可靠。
    static void TestSmallQrOnSheet()
    {
        string[] values = { "012345 DEMO-001-A PART-0001 SERIAL-001",
            "012345 DEMO-002-B PART-0001 SERIAL-001", "PART-0001 SERIAL-001" };
        int[] sizes = { 51, 72, 80 };
        using (Bitmap sheet = new Bitmap(1100, 460))
        {
            using (Graphics g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.White);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                for (int i = 0; i < values.Length; i++)
                {
                    int x = 100 + i * 180, y = 300 + i * 24, side = sizes[i];
                    g.DrawRectangle(Pens.Black, x - 75, 80, 150, 330);
                    BarcodeWriter writer = new BarcodeWriter();
                    writer.Format = BarcodeFormat.QR_CODE;
                    writer.Options.Margin = 0;
                    writer.Options.Width = writer.Options.Height = 300;
                    using (Bitmap part = writer.Write(values[i]))
                        g.DrawImage(part, x - side / 2, y - side / 2, side, side);
                }
            }
            sheet.Save("bin/Tests/three-qr.png", ImageFormat.Png);
            var codes = CodeLocator.Find(sheet);
            Check(codes.Count == values.Length, "three QR: expected 3, got " + codes.Count);
            for (int i = 0; i < values.Length; i++)
            {
                Check(codes[i].Code.BarcodeFormat == BarcodeFormat.QR_CODE && codes[i].Code.Text == values[i], "多标签 QR 内容");
                Check(Math.Abs(codes[i].X * sheet.Width - (100 + i * 180)) < 3 &&
                    Math.Abs(codes[i].Y * sheet.Height - (300 + i * 24)) < 3, "局部放大后 QR 位置");
            }
        }
    }

    static void TestRegion(string file)
    {
        ScanImage scan = ImageReader.Read(file);
        using (FileStream locked = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            ScanImage pair = ImageReader.ReadRegion(scan, new System.Windows.Int32Rect(196, 0, 392, 228));
            Check(pair.Codes.Count == 2 && scan.Codes.Count == 4, "选区只含两个码，整图结果不变");
            Check(Math.Abs(pair.Codes[0].X - 0.375) < 0.02 && Math.Abs(pair.Codes[1].X - 0.625) < 0.02, "坐标还原到整图");
            Check(pair.Preview == scan.Preview && pair.Width == scan.Width && pair.Height == scan.Height, "保留整图预览");
            ScanImage last = ImageReader.ReadRegion(scan, new System.Windows.Int32Rect(588, 0, 196, 228));
            Check(last.Code != null && last.Code.Text == "DEMO-001", "贴边单码");
            Check(ImageReader.ReadRegion(scan, new System.Windows.Int32Rect(0, 0, 24, 24)).Codes.Count == 0, "选区外条码不参与识别");
            bool invalid = false;
            try { ImageReader.ReadRegion(scan, new System.Windows.Int32Rect(780, 0, 100, 100)); }
            catch (ArgumentOutOfRangeException) { invalid = true; }
            Check(invalid, "拒绝越界选区");
        }
    }

    // 模拟拍屏：码面轻微变形，叠加像素间隙和水平扫描纹。使用模拟业务数据。
    static void TestScreenMatrix()
    {
        const string value = "[)>\u001e06\u001d1PDEMO+ABCD-EFGH-XX\u001dQ12\u001d10D2450\u001d1T12345678\u001d4LXX\u001e\u0004";
        var cells = new MultiFormatWriter().encode(value, BarcodeFormat.DATA_MATRIX, 0, 0);
        int n = cells.Width;
        using (Bitmap tile = new Bitmap(256, 230))
        using (Bitmap sheet = new Bitmap(920, 1160))
        {
            for (int y = 0; y < tile.Height; y++)
            for (int x = 0; x < tile.Width; x++)
            {
                double v = (y - 30 - 0.018 * (x - 24)) / 170.0;
                double u = (x - 24 - 14 * v) / (204 - 9 * v);
                bool dark = u >= 0 && u < 1 && v >= 0 && v < 1 && cells[n - 1 - (int)(v * n), (int)(u * n)];
                if (u * n - Math.Floor(u * n) < 0.07 || v * n - Math.Floor(v * n) < 0.05) dark = false;
                int gray = (dark ? 50 : 213) + (y % 4 - 2) * 6;
                tile.SetPixel(x, y, Color.FromArgb(gray, gray, gray));
            }
            using (Graphics g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.DimGray);
                g.FillRectangle(Brushes.WhiteSmoke, 64, 240, 600, 760);
                g.DrawImageUnscaled(tile, 184, 650);
            }
            string path = "bin/Tests/screen-matrix.png";
            sheet.Save(path, ImageFormat.Png);
            ScanImage full = ImageReader.Read(path);
            ScanImage crop = ImageReader.ReadRegion(full, new System.Windows.Int32Rect(184, 650, tile.Width, tile.Height));
            foreach (ScanImage scan in new ScanImage[] { crop, full })
            {
                Check(scan.Code != null && scan.Code.Text == value, (scan == full ? "full" : "region") + " screen matrix count=" + scan.Codes.Count);
                Check(Math.Abs(scan.Codes[0].X * sheet.Width - 312) < 8 && Math.Abs(scan.Codes[0].Y * sheet.Height - 767) < 8,
                    "拍屏矩阵码缩放后坐标错误");
            }
        }
    }

    static void Test()
    {
        TestScreenMatrix();
        TestSmallQrOnSheet();
        TestSidewaysLinear();
        TestDiagonalLinear(BarcodeFormat.CODE_93, 104);
        TestDiagonalLinear(BarcodeFormat.CODE_128, -26);
        TestTiltedMatrix();
        TestBlurredQr();
        TestFramedMatrix();
        string[] ascii = ("NUL SOH STX ETX EOT ENQ ACK BEL BS HT LF VT FF CR SO SI " +
            "DLE DC1 DC2 DC3 DC4 NAK SYN ETB CAN EM SUB ESC FS GS RS US DEL").Split(' ');
        for (int i = 0; i < ascii.Length; i++)
        {
            char control = (char)(i == 32 ? 127 : i);
            string token = "{" + ascii[i] + "}";
            Check(BarcodeText.Visible(control.ToString()) == token, "ASCII: " + token);
            ControlLabel info = BarcodeText.Label(control);
            Check(!String.IsNullOrEmpty(info.Meaning) && info.ToolTip.Contains(info.Meaning) &&
                info.ToolTip.Contains("0x" + ((int)control).ToString("X2")), "控制符解释：" + token);
            var parts = BarcodeText.Fields("X" + control + "Y");
            Check(parts.Count == 2 && parts[0].Separator == token && parts[1].Value == "Y", "字段：" + token);
        }
        Check(BarcodeText.Visible("A\u001d\u001e\u0004\r\n\0 ") == "A{GS}{RS}{EOT}{CR}{LF}{NUL} ", "控制符与空白");
        Check(BarcodeText.Visible("{LF}{HT}{0x0A}") == "{LF}{HT}{0x0A}" && BarcodeText.Fields("{LF}{HT}{0x0A}").Count == 1, "普通文本不解析");
        Check(BarcodeText.Visible("\u0085") == "{0x85}", "非 ASCII 控制字符保留十六进制");
        Check(BarcodeText.Visible("{GS}{RS}{EOT}") == "{GS}{RS}{EOT}", "字面量");
        Check(BarcodeText.Visible(null) == String.Empty, "空文本");
        var fields = BarcodeText.Fields("\u001dA\u001d\u001d{GS}\u001e\u0004");
        Check(fields.Count == 5 && fields[0].Value == "" && fields[2].Value == "", "首部与连续空段");
        Check(fields[1].Value == "A" && fields[1].Separator == "{GS}", "组分隔符");
        Check(fields[3].Value == "{GS}" && fields[3].Separator == "{RS}", "字面占位符不分行");
        Check(fields[4].Value == "" && fields[4].Separator == "{EOT}", "终止符不额外增加尾行");
        fields = BarcodeText.Fields("A\tB\r\nC\0D\u001fE");
        Check(fields.Count == 6 && fields[0].Separator == "{HT}" && fields[1].Separator == "{CR}", "制表符和回车");
        Check(fields[2].Value == "" && fields[2].Separator == "{LF}", "换行单独显示");
        Check(fields[3].Separator == "{NUL}" && fields[4].Separator == "{US}", "其他控制字符");
        Check(fields[5].Value == "E" && fields[5].Separator == "", "末段无分隔符");
        string url = "https://example.invalid/a,b/id-01.html?x=1&y=2";
        fields = BarcodeText.Fields(url);
        Check(fields.Count == 1 && fields[0].Value == url && fields[0].Separator == "", "网址不分行");
        Check(BarcodeText.Fields(" \u001e ").Count == 2, "保留普通空格");
        Check(BarcodeText.Fields("").Count == 0, "空文本不产生行");
        Directory.CreateDirectory("bin/Tests/Samples");
        string dir = "bin/Tests/Samples/";
        string a = "[)>\u001e06\u001d1PDEMO\u001dQ10\u001d4LCN\u001d\u0004";
        string b = "[)>\u001e06\u001d1PDEMO\u001dQ10\u001d4LCN\u001e\u0004";
        string c = "4LTH\u001d\u0004";
        string d = "A\u001d\u001dB{GS}\u001e\u0004 \r\n";
        RoundTrip(dir + "matrix-gs.png", ImageFormat.Png, BarcodeFormat.DATA_MATRIX, a, a);
        RoundTrip(dir + "matrix-rs.jpg", ImageFormat.Jpeg, BarcodeFormat.DATA_MATRIX, b, b);
        RoundTrip(dir + "matrix-th.bmp", ImageFormat.Bmp, BarcodeFormat.DATA_MATRIX, c, c);
        RoundTrip(dir + "qr.png", ImageFormat.Png, BarcodeFormat.QR_CODE, d, d);
        string json = "{\"miu_id\":\"123456789012345\"}\n";
        RoundTrip("bin/Tests/json-lf.png", ImageFormat.Png, BarcodeFormat.QR_CODE, json, json);
        RoundTrip(dir + "code128.png", ImageFormat.Png, BarcodeFormat.CODE_128, "ABC\u00f1123", "ABC\u001d123");
        RoundTrip(dir + "plain.png", ImageFormat.Png, BarcodeFormat.QR_CODE, "123456", "123456");
        string continuous = "[)>06KXX4K1PDEMO_P_600S_FE1PDEMO_P_600S_FEQ104S1234510D19031T100521544LCN";
        RoundTrip("bin/Tests/continuous.png", ImageFormat.Png, BarcodeFormat.DATA_MATRIX, continuous, continuous);
        string hyphenated = "[)>06K12345674K1P2000-ABC-ND1PABCQ1004S12345610D20011T123456784LTH";
        RoundTrip("bin/Tests/hyphenated.png", ImageFormat.Png, BarcodeFormat.DATA_MATRIX, hyphenated, hyphenated);
        string longLabel = "[)>\u001e06\u001dK1234567\u001d4K1\u001dP2050-DEMO-ND\u001d1PDEMO600S\u001dQ18";
        for (int i = 1; i <= 12; i++) longLabel += "\u001d1TLOT-20261225-" + i.ToString("D3");
        longLabel += "\u001d4LTH\u001e\u0004";
        RoundTrip("bin/Tests/long-label.png", ImageFormat.Png, BarcodeFormat.DATA_MATRIX, longLabel, longLabel);
        BarcodeFormat qr = BarcodeFormat.QR_CODE, dm = BarcodeFormat.DATA_MATRIX, linear = BarcodeFormat.CODE_128;
        TestStrip(dir + "four-qr.png", new BarcodeFormat[] { qr, qr, qr, qr }, new string[] { "DEMO-001", "DEMO-001", "DEMO-001", "DEMO-001" });
        TestStrip(dir + "mixed.png", new BarcodeFormat[] { qr, dm, linear, qr }, new string[] { "FIRST", a, "C1234", "LAST\u001dQ18" });
        TestStrip("bin/Tests/four-dm.png", new BarcodeFormat[] { dm, dm, dm, dm }, new string[] { a, b, a, b });
        TestStrip("bin/Tests/two-128.png", new BarcodeFormat[] { linear, linear }, new string[] { "ABC", "ABC" });
        TestPhotoMatrix();
        TestRegion(dir + "four-qr.png");
        string blank = "bin/Tests/blank.png";
        using (Bitmap image = new Bitmap(120, 120)) image.Save(blank, ImageFormat.Png);
        Check(ImageReader.Read(blank).Code == null, "无条码");
        File.WriteAllText(blank, "broken");
        bool bad = false;
        try { ImageReader.Read(blank); }
        catch (InvalidDataException) { bad = true; }
        Check(bad, "损坏的图片");
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                Test();
                Console.WriteLine("PASS: " + count);
            }
            foreach (string path in args)
            {
                ScanImage scan = ImageReader.Read(path);
                Console.WriteLine(Path.GetFileName(path) + ": " + scan.Codes.Count);
                foreach (LocatedCode item in scan.Codes)
                    Console.WriteLine("{0:F3},{1:F3} {2} {3}", item.X, item.Y, item.Code.BarcodeFormat, BarcodeText.Visible(item.Code.Text));
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
