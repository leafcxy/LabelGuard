using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using ZXing;
using PixelFormats = System.Windows.Media.PixelFormats;

namespace LabelGuard
{
    internal sealed class ScanImage
    {
        public BitmapSource Preview;
        public byte[] SourceBytes;
        public System.Collections.Generic.List<LocatedCode> Codes;
        public Result Code { get { return Codes.Count == 1 ? Codes[0].Code : null; } }
        public int Width;
        public int Height;
    }

    internal static class ImageReader
    {
        public static ScanImage Read(string path)
        {
            // 保留当前图片的编码数据，框选时不会锁定文件或误读被替换的同名图片。
            byte[] bytes;
            using (FileStream file = File.OpenRead(path))
            using (BinaryReader reader = new BinaryReader(file))
            {
                if (file.Length > 128L * 1024 * 1024)
                    throw new InvalidDataException("文件超过 128 MB，请压缩图片后重试。");
                bytes = reader.ReadBytes((int)file.Length);
            }
            using (MemoryStream stream = new MemoryStream(bytes, false))
            using (Bitmap bitmap = OpenBitmap(stream))
            {
                if ((long)bitmap.Width * bitmap.Height > 24000000 || bitmap.Width > 32768 || bitmap.Height > 32768)
                    throw new InvalidDataException("图片过大，请裁剪到条码附近后重试。");

                ScanImage scan = new ScanImage();
                scan.SourceBytes = bytes;
                scan.Width = bitmap.Width;
                scan.Height = bitmap.Height;
                scan.Preview = CreatePreview(bitmap);
                scan.Codes = CodeLocator.Find(bitmap);
                return scan;
            }
        }

        public static ScanImage ReadRegion(ScanImage original, Int32Rect area)
        {
            if (original == null) throw new ArgumentNullException("original");
            if (area.Width <= 0 || area.Height <= 0 || area.X < 0 || area.Y < 0 ||
                area.X > original.Width - area.Width || area.Y > original.Height - area.Height)
                throw new ArgumentOutOfRangeException("area");

            // 只把原始分辨率的选区交给解码器，预览和位置仍使用整图坐标。
            Rectangle box = new Rectangle(area.X, area.Y, area.Width, area.Height);
            using (MemoryStream stream = new MemoryStream(original.SourceBytes, false))
            using (Bitmap source = OpenBitmap(stream))
            using (Bitmap crop = source.Clone(box, source.PixelFormat))
            {
                var codes = CodeLocator.Find(crop, true);
                foreach (LocatedCode code in codes)
                {
                    code.X = (box.X + code.X * box.Width) / original.Width;
                    code.Y = (box.Y + code.Y * box.Height) / original.Height;
                }
                return new ScanImage { Preview = original.Preview, SourceBytes = original.SourceBytes,
                    Width = original.Width, Height = original.Height, Codes = codes };
            }
        }

        private static Bitmap OpenBitmap(Stream stream)
        {
            try { return new Bitmap(stream); }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException("无法打开图片，请检查文件是否完整，或另存为 PNG 后重试。", ex);
            }
        }

        public static Result Decode(Bitmap bitmap)
        {
            // 兼容已有的单码调用；遇到多码时不能代替用户选择。
            var codes = CodeLocator.Find(bitmap);
            return codes.Count == 1 ? codes[0].Code : null;
        }

        private static BitmapSource CreatePreview(Bitmap source)
        {
            double scale = Math.Min(1.0, 1600.0 / Math.Max(source.Width, source.Height));
            int w = Math.Max(1, (int)Math.Round(scale * source.Width));
            int h = Math.Max(1, (int)Math.Round(scale * source.Height));
            using (Bitmap preview = new Bitmap(w, h, PixelFormat.Format32bppRgb))
            {
                using (Graphics g = Graphics.FromImage(preview))
                {
                    g.Clear(Color.White);
                    g.DrawImage(source, 0, 0, w, h);
                }
                BitmapData data = preview.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, preview.PixelFormat);
                try
                {
                    BitmapSource image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null,
                        data.Scan0, data.Stride * h, data.Stride);
                    image.Freeze();
                    return image;
                }
                finally { preview.UnlockBits(data); }
            }
        }

        // 已有 WPF 图片时直接复制像素。返回独立位图，由调用者用 using 释放。
        public static Bitmap ToBitmap(BitmapSource source)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (source.Format != PixelFormats.Bgra32)
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            Bitmap target = new Bitmap(source.PixelWidth, source.PixelHeight, PixelFormat.Format32bppArgb);
            try
            {
                Rectangle rect = new Rectangle(0, 0, target.Width, target.Height);
                BitmapData data = target.LockBits(rect, ImageLockMode.WriteOnly, target.PixelFormat);
                try { source.CopyPixels(Int32Rect.Empty, data.Scan0, checked(data.Stride * rect.Height), data.Stride); }
                finally { target.UnlockBits(data); }
                return target;
            }
            catch { target.Dispose(); throw; }
        }
    }
}
