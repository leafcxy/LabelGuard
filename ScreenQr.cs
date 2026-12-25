using System;
using System.Collections.Generic;
using ZXing;
using ZXing.Common;
using ZXing.Multi.QrCode.Internal;

namespace LabelGuard
{
    // 屏幕将码格宽度取整到像素，窄格的中心可能偏离等距网格。仅对小区域做补扫。
    internal static class ScreenQr
    {
        private const int Pitch = 10; // 每格在校正图上的平均采样数
        private const int Radius = Pitch / 2;

        public static IEnumerable<Result> Recover(byte[] gray, int w, int h,
            IDictionary<DecodeHintType, object> hints, bool deep)
        {
            int low, high;
            PhotoRegions.GetLevels(gray, out low, out high);
            if (high - low < 24) yield break;
            int attempts = deep ? 8 : 2;
            int[] levels = deep ? new int[] { 50, 65, 55, 45, 60, 40 } : new int[] { 50, 65 };
            // 同一组定位点会在多个阈值下重复出现。按区域限制额外的透视重试。
            int perspectiveBudget = deep ? 16 : 8;
            byte[] enlarged = gray;
            for (int scale = 2; scale <= (deep ? 4 : 2) && Math.Max(w, h) * scale <= 1200; scale *= 2)
            {
                int width = w * scale, height = h * scale;
                enlarged = PhotoRegions.Enlarge(enlarged, width / 2, height / 2);
                foreach (int level in levels)
                {
                    int threshold = low + (high - low) * level / 100;
                    BitMatrix bits = new BitMatrix(width, height);
                    for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        if (enlarged[y * width + x] < threshold) bits[x, y] = true;
                    var groups = new MultiFinderPatternFinder(bits, null).findMulti(hints);
                    if (groups == null) continue;
                    bool decoded = false;
                    foreach (var group in groups)
                    {
                        var a = group.TopLeft;
                        var b = group.TopRight;
                        var c = group.BottomLeft;
                        double module = (a.EstimatedModuleSize + b.EstimatedModuleSize + c.EstimatedModuleSize) / 3;
                        double distance = (Distance(a, b) + Distance(a, c)) / 2;
                        // 定位方块中心之间相差 N-7 格，标准 QR 边长为 21 + 4k。
                        int size = 21 + 4 * (int)Math.Round((distance / module - 14) / 4);
                        if (size < 21 || size > 57) continue;
                        if (attempts-- == 0) yield break;
                        ResultPoint[] points = { Restore(c, scale), Restore(a, scale), Restore(b, scale) };
                        Result result = RecoverGrid(gray, w, h, points, size, hints, deep, ref perspectiveBudget);
                        if (result == null) continue;
                        decoded = true;
                        yield return result;
                    }
                    if (decoded) yield break;
                }
            }
        }

        private static double Distance(ResultPoint a, ResultPoint b)
        {
            double x = a.X - b.X, y = a.Y - b.Y;
            return Math.Sqrt(x * x + y * y);
        }

        private static ResultPoint Restore(ResultPoint p, int scale)
        {
            // Enlarge 把原始像素放在偶数下标，ZXing 的位置则从像素边缘开始计。
            return new ResultPoint((p.X - 0.5f) / scale + 0.5f, (p.Y - 0.5f) / scale + 0.5f);
        }

        private static Result RecoverGrid(byte[] gray, int w, int h, ResultPoint[] points, int size,
            IDictionary<DecodeHintType, object> hints, bool deep, ref int perspectiveBudget)
        {
            // 非整数缩放也会使定位中心偏移，先围绕码心微调总跨度。
            foreach (double adjustment in deep ? new double[] { 0, -0.5, 0.5 } : new double[] { 0 })
            {
                byte[] square = Straighten(gray, w, h, points, size, adjustment, 0, 0);
                if (square == null) continue;
                Result result = Decode(square, size, points, hints);
                if (result != null) return result;
            }
            // 斜拍时，先纠正主要倾斜方向，再在灰度图上重新寻找不等宽的行列边界。
            foreach (double tilt in deep ? new double[] { 0.03, -0.03, 0.055, -0.055 } : new double[] { 0.03, -0.03 })
            for (int axis = 0; axis < 2; axis++)
            {
                if (perspectiveBudget == 0) return null;
                perspectiveBudget--;
                byte[] square = Straighten(gray, w, h, points, size, 0, axis == 0 ? tilt : 0, axis == 1 ? tilt : 0);
                if (square == null) continue;
                Result result = Decode(square, size, points, hints);
                if (result != null) return result;
            }
            return null;
        }

        private static byte[] Straighten(byte[] gray, int w, int h, ResultPoint[] p, int size,
            double adjustment, double tiltX, double tiltY)
        {
            int side = size * Pitch;
            byte[] square = new byte[side * side];
            double span = (size - 7 - adjustment) * Pitch;
            double ax = p[2].X - p[1].X, ay = p[2].Y - p[1].Y;
            double bx = p[0].X - p[1].X, by = p[0].Y - p[1].Y;
            for (int row = 0; row < side; row++)
            for (int col = 0; col < side; col++)
            {
                double u = 0.5 + (col + 0.5 - side / 2) / span;
                double v = 0.5 + (row + 0.5 - side / 2) / span;
                if (tiltX != 0 || tiltY != 0) QrPerspective.Project(ref u, ref v, tiltX, tiltY);
                double x = p[1].X - 0.5 + ax * u + bx * v;
                double y = p[1].Y - 0.5 + ay * u + by * v;
                if (x < 0 || y < 0 || x >= w - 1 || y >= h - 1) return null;
                int index = (int)y * w + (int)x;
                double fx = x - (int)x, fy = y - (int)y;
                double top = gray[index] * (1 - fx) + gray[index + 1] * fx;
                double bottom = gray[index + w] * (1 - fx) + gray[index + w + 1] * fx;
                square[row * side + col] = (byte)(top * (1 - fy) + bottom * fy + 0.5);
            }
            return square;
        }

        private static int[] Boundaries(byte[] square, int size, bool vertical)
        {
            int side = size * Pitch;
            double[] edges = new double[side + 1];
            double total = 0;
            for (int i = 2; i <= side - 2; i++)
            {
                int step = vertical ? 1 : side;
                int start = (i - 2) * step;
                for (int j = 0; j < side; j++, start += vertical ? side : 1)
                    edges[i] += Math.Abs(square[start] - square[start + 3 * step]);
                total += edges[i];
            }

            // 动态规划选择整组边界。优先取灰度变化大的位置，限制偏移及相邻间距，
            // 避免窄格两侧吸附到同一条边上。偏移代价随整幅图的对比度变化。
            double penalty = total / (side + 1) * 0.025;
            int[,] previous = new int[size + 1, 2 * Radius + 1];
            double[,] scores = new double[size + 1, 2 * Radius + 1];
            for (int cell = 1; cell <= size; cell++)
            {
                int range = cell == size ? 0 : Radius;
                for (int i = Radius - range; i <= Radius + range; i++)
                {
                    int left = cell == 1 ? Radius : Math.Max(0, i - Radius);
                    int right = cell == 1 ? Radius : Math.Min(2 * Radius, i + Radius);
                    int best = left;
                    for (int j = left + 1; j <= right; j++)
                        if (scores[cell - 1, j] > scores[cell - 1, best]) best = j;
                    int offset = i - Radius;
                    previous[cell, i] = best;
                    scores[cell, i] = scores[cell - 1, best] + edges[cell * Pitch + offset] - penalty * offset * offset;
                }
            }
            int[] result = new int[size + 1];
            int index = Radius;
            for (int i = size; i > 0; i--)
            {
                result[i] = i * Pitch + index - Radius;
                index = previous[i, index];
            }
            return result;
        }

        private static Result Decode(byte[] square, int size, ResultPoint[] points, IDictionary<DecodeHintType, object> hints)
        {
            int[] xs = Boundaries(square, size, true), ys = Boundaries(square, size, false);
            int low, high;
            PhotoRegions.GetLevels(square, out low, out high);
            var decoder = new ZXing.QrCode.Internal.Decoder();
            DecoderResult first = null;
            // 分别取格内较宽、较窄的区域，要求两次独立取样都通过解码且文本一致。
            foreach (int trim in new int[] { 1, 2, 0 })
            {
                double[,] cells = new double[size, size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int sum = 0, count = 0;
                    for (int j = ys[y] + trim; j < ys[y + 1] - trim; j++)
                    for (int i = xs[x] + trim; i < xs[x + 1] - trim; i++)
                    {
                        sum += square[j * size * Pitch + i];
                        count++;
                    }
                    cells[x, y] = (double)sum / count;
                }
                foreach (int level in new int[] { 55, 50, 60 })
                {
                    double threshold = low + (high - low) * level / 100.0;
                    BitMatrix grid = new BitMatrix(size);
                    for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        // 按相邻格均值增强局部对比，补偿窄格被镜头模糊的影响。
                        double neighbors = cells[Math.Max(0, x - 1), y] + cells[Math.Min(size - 1, x + 1), y] +
                            cells[x, Math.Max(0, y - 1)] + cells[x, Math.Min(size - 1, y + 1)];
                        if (2 * cells[x, y] - neighbors / 4 < threshold) grid[x, y] = true;
                    }
                    DecoderResult decoded = decoder.decode(grid, hints);
                    if (decoded == null || String.IsNullOrEmpty(decoded.Text)) continue;
                    if (first == null) { first = decoded; break; }
                    if (first.Text != decoded.Text) return null;
                    return new Result(decoded.Text, decoded.RawBytes, points, BarcodeFormat.QR_CODE);
                }
            }
            return null;
        }
    }
}
