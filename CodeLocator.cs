using System;
using System.Collections.Generic;
using System.Drawing;
using ZXing;
using ZXing.Common;

namespace LabelGuard
{
    // 坐标相对于原图，而不是窗口、放大图或局部扫描区域。
    internal sealed class LocatedCode
    {
        public Result Code;
        public double X, Y;
        public double Span;
    }

    internal sealed class CodeLocator
    {
        private readonly List<LocatedCode> found = new List<LocatedCode>();
        private readonly BarcodeReader qr = Reader(BarcodeFormat.QR_CODE);
        private readonly BarcodeReader matrix = Reader(BarcodeFormat.DATA_MATRIX);
        private readonly BarcodeReader linear = Reader(BarcodeFormat.CODE_128, BarcodeFormat.CODE_93);
        private readonly int width, height;
        private int regions;

        private CodeLocator(Bitmap bitmap)
        {
            width = bitmap.Width;
            height = bitmap.Height;
        }

        private static BarcodeReader Reader(params BarcodeFormat[] formats)
        {
            DecodingOptions options = new DecodingOptions();
            options.AssumeGS1 = true;
            // 一维码读取器会在 TryHarder 下尝试竖向扫描，并将定位点还原到原图。
            options.TryHarder = true;
            options.PossibleFormats = formats;
            return new BarcodeReader { Options = options, AutoRotate = false };
        }

        public static List<LocatedCode> Find(Bitmap bitmap)
        {
            return Find(bitmap, false);
        }

        public static List<LocatedCode> Find(Bitmap bitmap, bool deepScan)
        {
            CodeLocator locator = new CodeLocator(bitmap);
            locator.Scan(bitmap, deepScan);
            // 纵向坐标有亚像素误差，同一排按横坐标排序。
            locator.found.Sort(delegate(LocatedCode a, LocatedCode b) { return a.Y.CompareTo(b.Y); });
            for (int first = 0; first < locator.found.Count; )
            {
                LocatedCode anchor = locator.found[first];
                int end = first + 1;
                while (end < locator.found.Count && (locator.found[end].Y - anchor.Y) * locator.height < anchor.Span * 0.35) end++;
                locator.found.Sort(first, end - first, new HorizontalOrder());
                first = end;
            }
            return locator.found;
        }

        private sealed class HorizontalOrder : IComparer<LocatedCode>
        {
            public int Compare(LocatedCode a, LocatedCode b) { return a.X.CompareTo(b.X); }
        }

        private void Scan(Bitmap bitmap, bool deepScan)
        {
            // 单独限定 QR 才会使用 QR 多码定位，保留内容相同的各个位置。
            Collect(qr.DecodeMultiple(bitmap), 1);
            int longest = Math.Max(width, height);
            if (longest <= 800)
            {
                int factor = longest <= 400 ? 4 : 2;
                using (Bitmap enlarged = new Bitmap(bitmap, width * factor, height * factor))
                    Collect(qr.DecodeMultiple(enlarged), factor);
            }
            Collect(linear.DecodeMultiple(bitmap), 1);
            // 分区可能切掉偏心码的边缘，整图也必须独立尝试四个方向。
            Add(DecodeMatrix(bitmap), 0, 0, 1, 1);

            // 在有限大小的工作图上，沿留白分开并排、上下或混排的条码。
            double ratio = Math.Min(1.0, 1600.0 / longest);
            int w = Math.Max(1, (int)Math.Round(width * ratio));
            int h = Math.Max(1, (int)Math.Round(height * ratio));
            if (Math.Min(w, h) < 16) return;
            using (Bitmap work = new Bitmap(w, h))
            {
                using (Graphics g = Graphics.FromImage(work))
                {
                    g.Clear(Color.White);
                    g.DrawImage(bitmap, 0, 0, w, h);
                }
                byte[] luminance = new BitmapLuminanceSource(work).Matrix;
                int low, high;
                PhotoRegions.GetLevels(luminance, out low, out high);
                ScanPhotoQr(luminance, w, h, low, high);
                Split(work, luminance, new Rectangle(0, 0, w, h), 0);
                // 有框线或文字干扰时，保留原版对偏心 Data Matrix 的补扫。
                ScanMatrixRegions(work);
                // 同图可能既有普通贴纸，又有金属反码，不能只在整图无结果时补扫。
                ScanPhotoRegions(luminance, w, h, deepScan);
                // 手动框选有时紧贴码边，无法从背景分出候选块。直接重试整个小选区。
                if (deepScan && Math.Max(w, h) <= 600 &&
                    !found.Exists(delegate(LocatedCode item) { return item.Code.BarcodeFormat == BarcodeFormat.QR_CODE; }))
                    foreach (Result result in ScreenQr.Recover(luminance, w, h, qr.Options.Hints, true))
                        Add(result, 0, 0, 1, 1);
                // 整图与框选共用兜底路径；保留所有常规识别结果和原图上的绿点位置。
                foreach (Result result in QrPerspective.Recover(luminance, w, h, qr.Options.Hints, found))
                    Add(result, 0, 0, (double)w / width, (double)h / height);
                if (high - low >= 24)
                {
                    int threshold = (low + high) / 2;
                    ScanTiltedMatrix(luminance, w, h, threshold);
                    // 屏摄时，原尺寸下可见的栅格会使定位边断开。缩小后重新寻找候选，
                    // 而不只是缩小已找到的码。整图和选区共用这条路径。
                    for (int factor = 2; factor <= 3 && Math.Min(w, h) / factor >= 48; factor++)
                    {
                        byte[] small = PhotoRegions.Reduce(luminance, w, h, factor);
                        ScanTiltedMatrix(small, w / factor, h / factor, threshold);
                    }
                    if (!found.Exists(delegate(LocatedCode item) { return linear.Options.PossibleFormats.Contains(item.Code.BarcodeFormat); }))
                        ScanDiagonalBars(luminance, w, h, threshold);
                }
            }
        }

        // 横竖扫描线会从斜条码的侧边穿出。只采样斜线，不生成多张旋转后的整图。
        private void ScanDiagonalBars(byte[] gray, int w, int h, int threshold)
        {
            var hints = linear.Options.Hints;
            var reader = new ZXing.OneD.MultiFormatOneDReader(hints);
            foreach (bool vertical in new bool[] { false, true })
            {
                int length = vertical ? h : w, across = vertical ? w : h;
                if (length < 60) continue;
                BitArray row = new BitArray(length);
                int[] delta = new int[length];
                foreach (int slope in new int[] { 1, -1, 2, -2, 3, -3, 4, -4 })
                {
                    if (vertical && Math.Abs(slope) == 4) continue; // 45° 已在另一方向扫描
                    for (int i = 0; i < length; i++) delta[i] = (i - length / 2) * slope / 4;
                    int extra = Math.Abs(delta[0]);
                    Result previous = null;
                    for (int line = -extra; line < across + extra; line += Math.Max(4, across / 160))
                    {
                        row.clear();
                        int transitions = 0;
                        bool dark = false;
                        for (int i = 0; i < length; i++)
                        {
                            int j = line + delta[i];
                            bool next = j >= 0 && j < across && gray[vertical ? i * w + j : j * w + i] < threshold;
                            if (next != dark) transitions++;
                            if (next) row[i] = true;
                            dark = next;
                        }
                        if (transitions < 30) { previous = null; continue; }
                        Result code = reader.decodeRow(0, row, hints);
                        bool reversed = code == null;
                        if (reversed)
                        {
                            row.reverse();
                            code = reader.decodeRow(0, row, hints);
                        }
                        // 相邻扫描线的码制和内容必须一致，避免把背景纹理误认成条码。
                        if (previous != null && code != null && previous.BarcodeFormat == code.BarcodeFormat && previous.Text == code.Text)
                        {
                            ResultPoint[] points = code.ResultPoints;
                            for (int k = 0; k < points.Length; k++)
                            {
                                float u = reversed ? length - 1 - points[k].X : points[k].X;
                                float v = line + (u - length / 2) * slope / 4;
                                points[k] = vertical ? new ResultPoint(v, u) : new ResultPoint(u, v);
                            }
                            Add(code, 0, 0, (double)w / width, (double)h / height);
                        }
                        previous = code;
                    }
                }
            }
        }

        private void ScanTiltedMatrix(byte[] gray, int w, int h, int threshold)
        {
            double sx = (double)w / width, sy = (double)h / height;
            foreach (MatrixRegion region in MatrixRegion.Find(gray, w, h, threshold))
            {
                bool known = found.Exists(delegate(LocatedCode item) {
                    return item.Code.BarcodeFormat == BarcodeFormat.DATA_MATRIX &&
                        Math.Abs(item.X * w - region.X) < item.Span * sx / 3 &&
                        Math.Abs(item.Y * h - region.Y) < item.Span * sy / 3;
                });
                if (known) continue;
                LuminanceSource aligned = region.Straighten(gray, w, h);
                Result result = DecodeMatrix(aligned);
                if (result == null && aligned.Width >= 80)
                {
                    // 重压缩后相邻黑格容易粘连。只对未读出的候选区补试偏暗阈值。
                    byte[] pixels = aligned.Matrix;
                    int low, high;
                    PhotoRegions.GetLevels(pixels, out low, out high);
                    if (high - low >= 24)
                    {
                        int cutoff = low + (high - low) / 3;
                        byte[] binary = new byte[pixels.Length];
                        for (int i = 0; i < pixels.Length; i++) binary[i] = pixels[i] < cutoff ? (byte)0 : (byte)255;
                        result = DecodeMatrix(new RGBLuminanceSource(binary, aligned.Width, aligned.Height,
                            RGBLuminanceSource.BitmapFormat.Gray8));
                    }
                }
                if (result == null) continue;
                region.RestorePoints(result.ResultPoints, aligned.Width);
                Add(result, 0, 0, sx, sy);
            }
        }

        private void ScanPhotoQr(byte[] gray, int w, int h, int low, int high)
        {
            // 直接对有尺寸上限的整图重试，避免局部裁剪切掉 QR 的三个定位图形。
            // 保留原始灰度供其他码制使用；不同阈值的结果仍按原图位置去重。
            byte[] binary = null;
            foreach (int threshold in PhotoRegions.QrThresholds(gray, low, high))
            {
                if (binary == null) binary = new byte[gray.Length];
                for (int i = 0; i < gray.Length; i++)
                    binary[i] = gray[i] < threshold ? (byte)0 : (byte)255;
                Result[] results = qr.DecodeMultiple(new RGBLuminanceSource(binary, w, h, RGBLuminanceSource.BitmapFormat.Gray8));
                if (results == null) continue;
                foreach (Result result in results) Add(result, 0, 0, (double)w / width, (double)h / height);
            }
        }

        private void ScanPhotoRegions(byte[] gray, int w, int h, bool deepScan)
        {
            int remaining = deepScan ? 6 : 3;
            double sx = (double)w / width, sy = (double)h / height;
            foreach (Rectangle box in PhotoRegions.Find(gray, w, h))
            {
                bool known = found.Exists(delegate(LocatedCode item) {
                    return item.Code.BarcodeFormat == BarcodeFormat.DATA_MATRIX &&
                        box.Contains((int)(item.X * w), (int)(item.Y * h));
                });
                if (known) continue;
                byte[] patch = PhotoRegions.Enhance(gray, w, box);
                Result code = ReadPatch(patch, box.Width, box.Height);
                int factor = 1;
                if (code == null && Math.Max(box.Width, box.Height) <= 100)
                {
                    factor = 2;
                    code = ReadPatch(PhotoRegions.Enlarge(patch, box.Width, box.Height), box.Width * 2, box.Height * 2);
                }
                Add(code, box.X * factor, box.Y * factor, sx * factor, sy * factor);
                if (code != null || remaining == 0 || Math.Min(box.Width, box.Height) < 48 ||
                    found.Exists(delegate(LocatedCode item) {
                        return item.Code.BarcodeFormat == BarcodeFormat.QR_CODE &&
                            box.Contains((int)(item.X * w), (int)(item.Y * h));
                    })) continue;
                remaining--;
                foreach (Result result in ScreenQr.Recover(patch, box.Width, box.Height, qr.Options.Hints, deepScan))
                    Add(result, box.X, box.Y, sx, sy);
            }
        }

        private Result ReadPatch(byte[] pixels, int w, int h)
        {
            LuminanceSource source = new RGBLuminanceSource(pixels, w, h, RGBLuminanceSource.BitmapFormat.Gray8);
            // 大截图中的小 QR 可能只在局部放大后可读，不能仅补扫 Data Matrix。
            return DecodeMatrix(source) ?? DecodeMatrix(source.invert()) ?? qr.Decode(source);
        }

        private Result DecodeMatrix(Bitmap bitmap)
        {
            return DecodeMatrix(new BitmapLuminanceSource(bitmap));
        }

        private Result DecodeMatrix(LuminanceSource source)
        {
            // 只旋转灰度数据，不改变输入位图，避免影响其他码制和后续分区。
            int originalWidth = source.Width, originalHeight = source.Height;
            for (int turn = 0; turn < 4; turn++)
            {
                if (turn > 0) source = source.rotateCounterClockwise();
                Result code = matrix.Decode(source);
                if (code == null) continue;

                // 每次逆时针旋转后宽高互换。倒序还原，非正方形不能始终用同一个宽度。
                ResultPoint[] points = code.ResultPoints;
                for (int step = turn; step > 0; step--)
                {
                    int beforeWidth = step % 2 == 1 ? originalWidth : originalHeight;
                    for (int i = 0; points != null && i < points.Length; i++)
                    {
                        ResultPoint p = points[i];
                        if (p != null) points[i] = new ResultPoint(beforeWidth - 1 - p.Y, p.X);
                    }
                }
                return code;
            }
            return null;
        }

        private void Collect(Result[] results, double factor)
        {
            if (results == null) return;
            foreach (Result result in results) Add(result, 0, 0, factor, factor);
        }

        private void Add(Result result, int offsetX, int offsetY, double scaleX, double scaleY)
        {
            if (result == null || String.IsNullOrEmpty(result.Text)) return;
            ResultPoint[] points = result.ResultPoints;
            if (points == null || points.Length < 2) return;
            double left = Double.MaxValue, top = Double.MaxValue, right = Double.MinValue, bottom = Double.MinValue;
            foreach (ResultPoint p in points)
            {
                if (p == null) continue;
                left = Math.Min(left, p.X); right = Math.Max(right, p.X);
                top = Math.Min(top, p.Y); bottom = Math.Max(bottom, p.Y);
            }
            if (right < left) return;
            double x = (left + right) / 2, y = (top + bottom) / 2;
            // QR 的第 4 点可能是校正图形，不能用所有点的平均值当中心。
            if (result.BarcodeFormat == BarcodeFormat.QR_CODE && points.Length >= 3 && points[0] != null && points[2] != null)
            {
                x = (points[0].X + points[2].X) / 2;
                y = (points[0].Y + points[2].Y) / 2;
            }
            x = (x + offsetX) / scaleX;
            y = (y + offsetY) / scaleY;
            if (x < 0 || y < 0 || x > width || y > height) return;
            double span = Math.Max((right - left) / scaleX, (bottom - top) / scaleY);
            foreach (LocatedCode previous in found)
            {
                if (previous.Code.BarcodeFormat != result.BarcodeFormat || previous.Code.Text != result.Text) continue;
                double tolerance = Math.Max(3, Math.Min(span, previous.Span) * 0.28);
                if (Math.Abs(previous.X * width - x) < tolerance && Math.Abs(previous.Y * height - y) < tolerance) return;
            }
            found.Add(new LocatedCode { Code = result, X = x / width, Y = y / height, Span = span });
        }

        // 按最宽的连续空行或空列分区；限定深度和扫描次数，避免对每个印刷字符解码。
        private void Split(Bitmap work, byte[] pixels, Rectangle area, int depth)
        {
            if (area.Width < 20 || area.Height < 12 || regions >= 40) return;
            bool[] columns = new bool[area.Width], rows = new bool[area.Height];
            for (int y = 0; y < area.Height; y++)
            {
                int start = (area.Y + y) * work.Width + area.X;
                for (int x = 0; x < area.Width; x++)
                    if (pixels[start + x] < 128) rows[y] = columns[x] = true;
            }
            int gap = Math.Max(3, Math.Min(area.Width, area.Height) / 40);
            int splitX = Gap(columns, ref gap);
            int splitY = Gap(rows, ref gap);
            if (depth < 8 && (splitY > 0 || splitX > 0))
            {
                Rectangle a = area, b = area;
                if (splitY > 0) { a.Height = splitY; b.Y += splitY; b.Height -= splitY; }
                else { a.Width = splitX; b.X += splitX; b.Width -= splitX; }
                Split(work, pixels, a, depth + 1);
                Split(work, pixels, b, depth + 1);
                return;
            }
            int l = Array.IndexOf(columns, true), t = Array.IndexOf(rows, true);
            int w = Array.LastIndexOf(columns, true) - l + 1, h = Array.LastIndexOf(rows, true) - t + 1;
            if (w < 20 || h < 12) return;
            regions++;
            int pad = Math.Max(8, Math.Min(w, h) / 8);
            int ox = area.X + l - pad, oy = area.Y + t - pad;
            using (Bitmap tile = new Bitmap(w + 2 * pad, h + 2 * pad))
            {
                using (Graphics g = Graphics.FromImage(tile))
                {
                    g.Clear(Color.White);
                    g.DrawImage(work, new Rectangle(pad, pad, w, h), new Rectangle(ox + pad, oy + pad, w, h), GraphicsUnit.Pixel);
                }
                Result hit = DecodeMatrix(tile) ?? qr.Decode(tile) ?? linear.Decode(tile);
                Add(hit, ox, oy, (double)work.Width / width, (double)work.Height / height);
            }
        }

        private static int Gap(bool[] ink, ref int longest)
        {
            int split = 0, last = -1;
            for (int i = 0; i < ink.Length; i++)
            {
                if (!ink[i]) continue;
                if (last >= 0 && i - last - 1 > longest)
                {
                    longest = i - last - 1;
                    split = (i + last + 1) / 2;
                }
                last = i;
            }
            return split;
        }

        private void ScanMatrixRegions(Bitmap work)
        {
            int w = work.Width, h = work.Height;
            int radius = Math.Min(w, h) * 3 / 10;
            if (radius < 16) return;
            double sx = (double)w / width, sy = (double)h / height;
            using (Bitmap tile = new Bitmap(2 * radius, 2 * radius))
            {
                for (int row = 1; row <= 5; row += 2)
                for (int col = 1; col <= 5; col += 2)
                {
                    int ox = (int)Math.Round(w * col / 6.0) - radius;
                    int oy = (int)Math.Round(h * row / 6.0) - radius;
                    using (Graphics g = Graphics.FromImage(tile))
                    {
                        g.Clear(Color.White);
                        g.DrawImageUnscaled(work, -ox, -oy);
                    }
                    Add(DecodeMatrix(tile), ox, oy, sx, sy);
                }
            }
        }
    }
}
