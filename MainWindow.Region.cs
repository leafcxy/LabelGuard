using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LabelGuard
{
    public partial class MainWindow
    {
        private sealed class RegionJob
        {
            public ScanImage Image;
            public Int32Rect Area;
        }

        private ScanImage original;
        private int originalIndex = -1;
        private Int32Rect region = Int32Rect.Empty;
        private bool selecting;
        private Point? dragStart;
        private string previousStatus;

        // 与预览图的 Stretch=Uniform 共用同一坐标系，排除上下或左右的留白。
        private Rect ImageBounds()
        {
            if (original == null) return Rect.Empty;
            double w = SelectionLayer.ActualWidth, h = SelectionLayer.ActualHeight;
            if (w <= 0 || h <= 0) return Rect.Empty;
            double scale = Math.Min(w / original.Preview.PixelWidth, h / original.Preview.PixelHeight);
            double iw = original.Preview.PixelWidth * scale, ih = original.Preview.PixelHeight * scale;
            return new Rect((w - iw) / 2, (h - ih) / 2, iw, ih);
        }

        private void UpdateRegionTools()
        {
            bool ready = original != null && !worker.IsBusy;
            RegionButton.IsEnabled = ready;
            RestoreButton.IsEnabled = ready && !region.IsEmpty && !selecting;
            RegionAction.Text = selecting ? "取消框选" : region.IsEmpty ? "框选识别" : "重新框选";
            SelectionLayer.IsHitTestVisible = selecting;
            MarkerLayer.Visibility = selecting ? Visibility.Hidden : Visibility.Visible;
            CodeNavigator.IsEnabled = !selecting;
        }

        private void ToggleSelection(object sender, RoutedEventArgs e)
        {
            if (original == null || worker.IsBusy) return;
            if (selecting) { CancelSelection(); return; }
            selecting = true;
            previousStatus = Status.Text;
            Status.Text = "请在图片内拖框，松开鼠标识别，按 Esc 取消。";
            UpdateRegionTools();
            DrawFrame(Rect.Empty);
        }

        private void CancelSelection()
        {
            if (!selecting) return;
            selecting = false;
            dragStart = null;
            if (SelectionLayer.IsMouseCaptured) SelectionLayer.ReleaseMouseCapture();
            Status.Text = previousStatus;
            UpdateRegionTools();
            ShowRegion();
        }

        private void BeginDrag(object sender, MouseButtonEventArgs e)
        {
            Point point = e.GetPosition(SelectionLayer);
            if (!selecting || !ImageBounds().Contains(point)) return;
            if (SelectionLayer.CaptureMouse()) dragStart = point;
            e.Handled = true;
        }

        private void MoveDrag(object sender, MouseEventArgs e)
        {
            if (!dragStart.HasValue) return;
            if (e.LeftButton != MouseButtonState.Pressed) { CancelSelection(); return; }
            DrawFrame(Rect.Intersect(ImageBounds(), new Rect(dragStart.Value, e.GetPosition(SelectionLayer))));
        }

        private void EndDrag(object sender, MouseButtonEventArgs e)
        {
            if (!dragStart.HasValue) return;
            FinishSelection(dragStart.Value, e.GetPosition(SelectionLayer));
            e.Handled = true;
        }

        private void SelectionCaptureLost(object sender, MouseEventArgs e)
        {
            if (dragStart.HasValue) CancelSelection();
        }

        private void FinishSelection(Point start, Point end)
        {
            if (!selecting) return;
            Rect bounds = ImageBounds();
            Rect box = Rect.Intersect(bounds, new Rect(start, end));
            CancelSelection();
            if (!bounds.Contains(start) || box.IsEmpty || box.Width < 4 || box.Height < 4)
            {
                Status.Text = "选区太小，请重新框选完整条码。";
                return;
            }

            // 左上向下取整，右下向上取整，保留边界上不足一个预览像素的条纹。
            double sx = original.Width / bounds.Width, sy = original.Height / bounds.Height;
            int x = Math.Max(0, (int)Math.Floor((box.Left - bounds.Left) * sx));
            int y = Math.Max(0, (int)Math.Floor((box.Top - bounds.Top) * sy));
            int right = Math.Min(original.Width, (int)Math.Ceiling((box.Right - bounds.Left) * sx));
            int bottom = Math.Min(original.Height, (int)Math.Ceiling((box.Bottom - bounds.Top) * sy));
            if (right - x < 16 || bottom - y < 16)
            {
                Status.Text = "选区像素不足，请重新框选更大的范围。";
                return;
            }
            region = new Int32Rect(x, y, right - x, bottom - y);
            ClearResults();
            ShowRegion();
            OpenButton.IsEnabled = false;
            Hint.Text = Status.Text = "正在识别选区…";
            worker.RunWorkerAsync(new RegionJob { Image = original, Area = region });
            UpdateRegionTools();
        }

        private void RestoreImage(object sender, RoutedEventArgs e)
        {
            if (original == null || worker.IsBusy || selecting) return;
            region = Int32Rect.Empty;
            ClearResults();
            ShowRegion();
            ShowResults(original);
        }

        private void ShowRegion()
        {
            Rect bounds = ImageBounds();
            if (bounds.IsEmpty || region.IsEmpty || selecting) { DrawFrame(Rect.Empty); return; }
            double sx = bounds.Width / original.Width, sy = bounds.Height / original.Height;
            DrawFrame(new Rect(bounds.Left + region.X * sx, bounds.Top + region.Y * sy,
                region.Width * sx, region.Height * sy));
        }

        private void DrawFrame(Rect box)
        {
            if (box.IsEmpty || box.Width < 1 || box.Height < 1)
            {
                SelectionShade.Data = null;
                SelectionFrame.Visibility = Visibility.Collapsed;
                return;
            }
            GeometryGroup mask = new GeometryGroup { FillRule = FillRule.EvenOdd };
            mask.Children.Add(new RectangleGeometry(ImageBounds()));
            mask.Children.Add(new RectangleGeometry(box));
            SelectionShade.Data = mask;
            Canvas.SetLeft(SelectionFrame, box.Left);
            Canvas.SetTop(SelectionFrame, box.Top);
            SelectionFrame.Width = box.Width;
            SelectionFrame.Height = box.Height;
            SelectionFrame.Visibility = Visibility.Visible;
        }
    }
}
