using System;
using System.Collections.Generic;
using ZXing;
using ZXing.Common;
using ZXing.Multi.QrCode.Internal;

namespace LabelGuard
{
    // 低版本 QR 可能只有三个定位图形。斜拍时，第四角不一定在平行四边形的顶点。
    internal static class QrPerspective
    {
        private static readonly double[] Offsets = { 0, 0.02, -0.02, 0.04, -0.04, 0.06, -0.06 };

        public static IEnumerable<Result> Recover(byte[] gray, int width, int height,
            IDictionary<DecodeHintType, object> hints, List<LocatedCode> known)
        {
            var source = new RGBLuminanceSource(gray, width, height, RGBLuminanceSource.BitmapFormat.Gray8);
            BitMatrix pixels = new HybridBinarizer(source).BlackMatrix;
            if (pixels == null) yield break;
            DetectorResult[] candidates = new MultiDetector(pixels).detectMulti(hints);
            if (candidates == null) yield break;

            int attempts = 0;
            foreach (DetectorResult candidate in candidates)
            {
                // ZXing 返回顺序：左下、左上、右上、可选的校正点。已有校正点时沿用标准路径。
                ResultPoint[] points = candidate.Points;
                if (points == null || points.Length != 3) continue;
                int size = candidate.Bits.Width;
                if (size < 21 || size > 57 || candidate.Bits.Height != size) continue;
                double x = (points[0].X + points[2].X) / (2 * width);
                double y = (points[0].Y + points[2].Y) / (2 * height);
                if (known.Exists(delegate(LocatedCode item) {
                    return item.Code.BarcodeFormat == BarcodeFormat.QR_CODE &&
                        Math.Abs(item.X - x) * width < 4 && Math.Abs(item.Y - y) * height < 4;
                })) continue;

                // 限制密集图或误检时的计算量，优先保留常规识别结果。
                if (++attempts > 12) yield break;
                Result result = Decode(pixels, size, points, hints);
                if (result != null) yield return result;
            }
        }

        private static Result Decode(BitMatrix pixels, int size, ResultPoint[] points,
            IDictionary<DecodeHintType, object> hints)
        {
            var decoder = new ZXing.QrCode.Internal.Decoder();
            DecoderResult first = null;
            foreach (double tiltX in Offsets)
            foreach (double tiltY in Offsets)
            {
                BitMatrix grid = Sample(pixels, size, points, tiltX, tiltY);
                if (grid == null) continue;
                DecoderResult decoded = decoder.decode(grid, hints);
                if (decoded == null || String.IsNullOrEmpty(decoded.Text)) continue;
                // 通过 ZXing 纠错后，还需第二种取样与第一次解码内容一致。
                if (first == null) { first = decoded; continue; }
                if (first.Text != decoded.Text) return null;
                return new Result(decoded.Text, decoded.RawBytes, points, BarcodeFormat.QR_CODE);
            }
            return null;
        }

        // u、v 是沿两条定位轴的相对位置。固定三个定位中心，只补偿远端收缩。
        public static void Project(ref double u, ref double v, double tiltX, double tiltY)
        {
            double scale = 1 + tiltX * u + tiltY * v;
            u *= (1 + tiltX) / scale;
            v *= (1 + tiltY) / scale;
        }

        private static BitMatrix Sample(BitMatrix pixels, int size, ResultPoint[] points, double tiltX, double tiltY)
        {
            ResultPoint origin = points[1];
            double ax = points[2].X - origin.X, ay = points[2].Y - origin.Y;
            double bx = points[0].X - origin.X, by = points[0].Y - origin.Y;
            BitMatrix grid = new BitMatrix(size);
            // 定位图形宽 7 格，中心落在第 3 格（从 0 开始）。将三个中心固定，
            // 只改变两个轴的透视收缩量，直接投影格中心，避免放大整张图。
            for (int row = 0; row < size; row++)
            for (int col = 0; col < size; col++)
            {
                double u = (col - 3.0) / (size - 7), v = (row - 3.0) / (size - 7);
                Project(ref u, ref v, tiltX, tiltY);
                int x = (int)Math.Floor(origin.X + u * ax + v * bx);
                int y = (int)Math.Floor(origin.Y + u * ay + v * by);
                if (x < 0 || x >= pixels.Width || y < 0 || y >= pixels.Height) return null;
                if (pixels[x, y]) grid[col, row] = true;
            }
            return grid;
        }
    }
}
