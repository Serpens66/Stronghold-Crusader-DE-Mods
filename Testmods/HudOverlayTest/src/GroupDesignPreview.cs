using System;
using System.Reflection;
using Noesis;

namespace HudOverlayTest
{
    internal static class GroupDesignPreview
    {
        internal static Border Build(StackPanel row, Type overlay)
        {
            var cells = new StackPanel { Orientation = Orientation.Horizontal };
            var first = (StackPanel)row.Children[1];
            var source = ((Image)((Border)first.Children[0]).Child).Source;
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var makeCell = overlay.GetMethod("TroopCell", flags);
            var label = overlay.GetMethod("Label", flags);
            foreach (string value in new[] { "7", "28", "345", "1234" })
            {
                var count = label.Invoke(null, new object[] { value });
                cells.Children.Add((StackPanel)makeCell.Invoke(null, new object[] { new Image { Source = source }, count }));
            }
            return new Border
            {
                Child = cells, IsHitTestVisible = false, Padding = new Thickness(3),
                Background = new SolidColorBrush(Color.FromArgb(155, 55, 55, 55))
            };
        }

        internal static void Verify(Border samples, Action<string> log)
        {
            var cells = (StackPanel)samples.Child;
            double firstWidth = 0;
            for (int i = 0; i < 4; i++)
            {
                var cell = (StackPanel)cells.Children[i];
                var frame = (Border)cell.Children[0];
                var icon = (Image)frame.Child;
                var count = (TextBlock)cell.Children[1];
                if (i == 0) firstWidth = frame.ActualWidth;
                log($"count {count.Text} width {count.ActualWidth} icon {icon.ActualWidth} frame {frame.ActualWidth} cell {cell.ActualWidth}");
                if (icon.ActualWidth <= 0 || count.ActualWidth <= 0 ||
                    Math.Abs(frame.ActualWidth - firstWidth) > 1 ||
                    Math.Abs(frame.ActualWidth - icon.ActualWidth - 2) > 1 ||
                    Math.Abs(cell.ActualWidth - Math.Max(frame.ActualWidth, count.ActualWidth)) > 1)
                    throw new InvalidOperationException("Unexpected control group cell width for " + count.Text);
            }
        }
    }
}
