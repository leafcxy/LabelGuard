using System;
using System.Collections.Generic;
using System.Drawing;

namespace LabelGuard
{
    // 照片通常没有贯穿整张图的白边。寻找横纵两个方向都频繁变化的小块，
    // 拼成紧凑的候选区域；是否真是条码仍由 ZXing 解码决定。
    internal static class PhotoRegions
    {
        private const int MaxRegions = 8;

        // 排除少量极暗阴影和高光，估计照片的有效亮度范围。
        public static void GetLevels(byte[] gray, out int low, out int high)
        {
            int[] histogram = new int[256];
            foreach (byte value in gray) histogram[value]++;
            low = 0;
            high = 255;
            int trim = gray.Length / 20;
            int remaining = trim;
            while (histogram[low] <= remaining) remaining -= histogram[low++];
            remaining = trim;
            while (histogram[high] <= remaining) remaining -= histogram[high--];
            // 小贴纸可能不足整幅图的 5%，此时不能把整张标签作为离群像素滤掉。
            if (high - low < 24)
            {
                low = Array.FindIndex(histogram, delegate(int n) { return n > 0; });
                high = Array.FindLastIndex(histogram, delegate(int n) { return n > 0; });
            }
        }

        public static IEnumerable<int> QrThresholds(byte[] gray, int low, int high)
        {
            int range = high - low;
            if (range < 24) yield break;

            // 已经是黑白两色的条码图不需要再分档。
            int start = low + range / 5, end = high - range / 5;
            int i = 0;
            while (i < gray.Length && (gray[i] < start || gray[i] >= end)) i++;
            if (i == gray.Length) yield break;
            yield return low + range * 72 / 100;
            yield return low + range * 58 / 100;
            yield return low + range * 84 / 100;
        }

        public static IEnumerable<Rectangle> Find(byte[] gray, int width, int height)
        {
            // 低对比度刻印用较低亮度差、较高密度门槛，避免 JPEG 噪点连成一片。
            foreach (Rectangle box in Find(gray, width, height, 6, 12, 9)) yield return box;
            // 小码与网格对齐时部分边缘容易漏掉，换用不同尺度补扫。
            foreach (int size in new int[] { 6, 8, 5 })
            {
                int minEdges = Math.Max(size, (size * size + 6) / 7);
                foreach (Rectangle box in Find(gray, width, height, size, 16, minEdges)) yield return box;
            }
        }

        private static IEnumerable<Rectangle> Find(byte[] gray, int width, int height, int cellSize, int contrast, int minEdges)
        {
            int cols = (width - 2) / cellSize;
            int rows = (height - 2) / cellSize;
            // 从中心向外对齐，减小手机横竖拍摄时边缘余数导致的定位差异。
            int x0 = (width - cols * cellSize) / 2, y0 = (height - rows * cellSize) / 2;
            // 四周各留一个空格，扩展相邻块时不会从行尾跨到下一行。
            int stride = cols + 2;
            bool[] active = new bool[stride * (rows + 2)];
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                int start = (y * cellSize + y0) * width + x * cellSize + x0;
                int horizontal = 0, vertical = 0;
                for (int dy = 0; dy < cellSize; dy++, start += width)
                for (int p = start; p < start + cellSize; p++)
                {
                    if (Math.Abs(gray[p - 1] - gray[p + 1]) >= contrast) horizontal++;
                    if (Math.Abs(gray[p - width] - gray[p + width]) >= contrast) vertical++;
                }
                active[(y + 1) * stride + x + 1] = Math.Min(horizontal, vertical) >= minEdges;
            }

            int[] queue = new int[cols * rows];
            int[] steps = { -1, 1, -stride, stride };
            List<Rectangle> candidates = new List<Rectangle>();
            for (int seed = 0; seed < active.Length; seed++)
            {
                if (!active[seed]) continue;
                active[seed] = false;
                queue[0] = seed;
                int count = 1, left = cols, top = rows, right = 0, bottom = 0;
                for (int i = 0; i < count; i++)
                {
                    int cell = queue[i], x = cell % stride - 1, y = cell / stride - 1;
                    left = Math.Min(left, x); right = Math.Max(right, x + 1);
                    top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1);
                    foreach (int step in steps)
                    {
                        int adjacent = cell + step;
                        if (!active[adjacent]) continue;
                        active[adjacent] = false;
                        queue[count++] = adjacent;
                    }
                }
                int w = right - left, h = bottom - top;
                int side = Math.Max(w, h);
                // 排除零散文字、线条和太大的背景纹理，限定旧设备的补扫开销。
                if (Math.Min(w, h) < 5 || side > Math.Min(w, h) * 1.5 ||
                    side * cellSize > 300 || count * 2 < w * h) continue;
                int padding = Math.Max(8, side * cellSize / 10);
                Rectangle box = new Rectangle(x0 + left * cellSize, y0 + top * cellSize, w * cellSize, h * cellSize);
                box.Inflate(padding, padding);
                box.Intersect(new Rectangle(0, 0, width, height));
                candidates.Add(box);
            }
            candidates.Sort(delegate(Rectangle a, Rectangle b) { return (b.Width * b.Height).CompareTo(a.Width * a.Height); });
            for (int i = 0; i < Math.Min(MaxRegions, candidates.Count); i++) yield return candidates[i];
        }

        // 块平均后再定位，可减弱拍摄显示器时的细条纹和模块间隙。
        public static byte[] Reduce(byte[] gray, int width, int height, int factor)
        {
            int w = width / factor, h = height / factor;
            byte[] reduced = new byte[w * h];
            int count = factor * factor;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int start = (y * width + x) * factor;
                int sum = 0;
                for (int dy = 0; dy < factor; dy++, start += width)
                for (int dx = 0; dx < factor; dx++) sum += gray[start + dx];
                reduced[y * w + x] = (byte)((sum + count / 2) / count);
            }
            return reduced;
        }

        // 只对小区域做 2 倍双线性插值，不放大整张照片。
        public static byte[] Enlarge(byte[] patch, int w, int h)
        {
            byte[] result = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int top = y * w, bottom = Math.Min(y + 1, h - 1) * w;
                int right = Math.Min(x + 1, w - 1);
                int a = patch[top + x], b = patch[top + right], c = patch[bottom + x], d = patch[bottom + right];
                int p = 4 * top + 2 * x;
                result[p] = (byte)a;
                result[p + 1] = (byte)((a + b) / 2);
                result[p + 2 * w] = (byte)((a + c) / 2);
                result[p + 2 * w + 1] = (byte)((a + b + c + d) / 4);
            }
            return result;
        }

        public static byte[] Enhance(byte[] gray, int stride, Rectangle box)
        {
            byte[] patch = new byte[box.Width * box.Height];
            for (int y = 0; y < box.Height; y++)
                Array.Copy(gray, (box.Y + y) * stride + box.X, patch, y * box.Width, box.Width);

            // 在局部拉伸对比度，避免金属表面的浅色刻印被整张照片的明暗范围淹没。
            int low = 255, high = 0;
            foreach (byte value in patch)
            {
                if (value < low) low = value;
                if (value > high) high = value;
            }
            if (high > low)
                for (int i = 0; i < patch.Length; i++) patch[i] = (byte)((patch[i] - low) * 255 / (high - low));
            return patch;
        }
    }
}
