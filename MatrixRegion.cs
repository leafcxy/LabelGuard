using System;
using System.Collections.Generic;
using ZXing;

namespace LabelGuard
{
    // Data Matrix 的两条实边连成 L 形。用连通区域的外接矩形估算倾角，
    // 只旋转小块，不旋转整幅照片；最终是否有效仍由 ZXing 解码决定。
    internal sealed class MatrixRegion
    {
        public double X, Y;
        private double cosine, sine;
        private int side;

        public static IEnumerable<MatrixRegion> Find(byte[] gray, int w, int h, int threshold)
        {
            int stride = w + 2;
            bool[] dark = new bool[stride * (h + 2)];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                dark[(y + 1) * stride + x + 1] = gray[y * w + x] < threshold;

            int[] steps = { -1, 1, -stride, stride };
            Queue<int> pending = new Queue<int>();
            int[] left = new int[h], right = new int[h];
            List<MatrixRegion> regions = new List<MatrixRegion>();
            for (int seed = stride + 1; seed < dark.Length; seed++)
            {
                if (!dark[seed]) continue;
                dark[seed] = false;
                pending.Enqueue(seed);
                int top = seed / stride - 1, bottom = top - 1;
                int minX = w, maxX = 0, count = 0;
                while (pending.Count > 0)
                {
                    int p = pending.Dequeue();
                    int x = p % stride - 1, y = p / stride - 1;
                    if (y > bottom)
                    {
                        bottom = y;
                        left[y] = right[y] = x;
                    }
                    left[y] = Math.Min(left[y], x);
                    right[y] = Math.Max(right[y], x);
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    count++;
                    foreach (int step in steps)
                    {
                        int next = p + step;
                        if (!dark[next]) continue;
                        dark[next] = false;
                        pending.Enqueue(next);
                    }
                }
                int width = maxX - minX + 1, height = bottom - top + 1;
                int size = Math.Max(width, height);
                if (size < 32 || size > 360 || Math.Min(width, height) < Math.Max(14, size * 0.2)) continue;
                double fill = (double)count / (width * height);
                if (fill < 0.1 || fill > 0.7) continue;
                MatrixRegion region = Fit(left, right, top, bottom);
                if (region != null) regions.Add(region);
            }
            // 限制复杂背景上的额外解码次数。
            regions.Sort(delegate(MatrixRegion a, MatrixRegion b) { return b.side.CompareTo(a.side); });
            for (int i = 0; i < Math.Min(16, regions.Count); i++) yield return regions[i];
        }

        private static MatrixRegion Fit(int[] left, int[] right, int top, int bottom)
        {
            // 四向旋转由解码器处理，只需搜索一个直角范围。每行只投影两个端点。
            double best = Double.MaxValue;
            MatrixRegion result = null;
            for (int degrees = -45; degrees < 45; degrees++)
            {
                double radians = degrees * Math.PI / 180;
                double c = Math.Cos(radians), s = Math.Sin(radians);
                double u0 = Double.MaxValue, v0 = Double.MaxValue, u1 = Double.MinValue, v1 = Double.MinValue;
                for (int y = top; y <= bottom; y++)
                {
                    u0 = Math.Min(u0, c * left[y] + s * y);
                    u1 = Math.Max(u1, c * right[y] + s * y);
                    double a = c * y - s * left[y], b = c * y - s * right[y];
                    v0 = Math.Min(v0, Math.Min(a, b));
                    v1 = Math.Max(v1, Math.Max(a, b));
                }
                double w = u1 - u0 + 1, h = v1 - v0 + 1;
                if (w * h >= best) continue;
                best = w * h;
                if (Math.Min(w, h) < 0.2 * Math.Max(w, h)) { result = null; continue; }
                double u = (u0 + u1) / 2, v = (v0 + v1) / 2;
                result = new MatrixRegion { X = c * u - s * v, Y = s * u + c * v,
                    cosine = c, sine = s, side = (int)Math.Ceiling(Math.Max(w, h)) };
            }
            return result;
        }

        public LuminanceSource Straighten(byte[] gray, int width, int height)
        {
            int pad = Math.Max(6, side / 10), length = side + 2 * pad;
            byte[] patch = new byte[length * length];
            double center = (length - 1) / 2.0;
            for (int y = 0; y < length; y++)
            for (int x = 0; x < length; x++)
            {
                double px = X + cosine * (x - center) - sine * (y - center);
                double py = Y + sine * (x - center) + cosine * (y - center);
                if (px < 0 || py < 0 || px >= width - 1 || py >= height - 1)
                {
                    patch[y * length + x] = 255;
                    continue;
                }
                // 双线性采样，防止旋转取整造成窄模块断裂。
                int p = (int)py * width + (int)px;
                double dx = px - (int)px, dy = py - (int)py;
                double a = gray[p] * (1 - dx) + gray[p + 1] * dx;
                double b = gray[p + width] * (1 - dx) + gray[p + width + 1] * dx;
                patch[y * length + x] = (byte)Math.Round(a * (1 - dy) + b * dy);
            }
            return new RGBLuminanceSource(patch, length, length, RGBLuminanceSource.BitmapFormat.Gray8);
        }

        public void RestorePoints(ResultPoint[] points, int length)
        {
            double center = (length - 1) / 2.0;
            for (int i = 0; points != null && i < points.Length; i++)
            {
                if (points[i] == null) continue;
                double u = points[i].X - center, v = points[i].Y - center;
                points[i] = new ResultPoint((float)(X + cosine * u - sine * v), (float)(Y + sine * u + cosine * v));
            }
        }
    }
}
