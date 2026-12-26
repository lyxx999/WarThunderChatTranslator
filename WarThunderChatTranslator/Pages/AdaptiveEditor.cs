using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WarThunderChatTranslator.Pages
{
    internal static class AdaptiveEditor
    {
        public static void Configure(params TextBox[] editors)
        {
            foreach (var box in editors)
            {
                box.TextWrapping = TextWrapping.Wrap;
                box.HorizontalAlignment = HorizontalAlignment.Stretch;
                box.VerticalAlignment = VerticalAlignment.Top;
                ScrollViewer.SetHorizontalScrollMode(box, ScrollMode.Disabled);
                ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Disabled);
                ScrollViewer.SetVerticalScrollMode(box, ScrollMode.Enabled);
                ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
                box.Loaded += OnLoaded;
            }
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            var box = (TextBox)sender;
            box.Loaded -= OnLoaded;
            for (DependencyObject p = box; p != null; p = VisualTreeHelper.GetParent(p))
            {
                if (p is WinUICommunity.SettingsCard card)
                {
                    card.ContentAlignment = WinUICommunity.ContentAlignment.Vertical;
                    card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    // Reserve the SettingsCard icon column and both margins.
                    void Fit() => box.Width = System.Math.Max(1, card.ActualWidth - 88);
                    Fit();
                    card.SizeChanged += (_, _) => Fit();
                    break;
                }
            }
            // Measure ten lines with the same template, including its padding and borders.
            var sample = new TextBox
            {
                Style = box.Style, FontFamily = box.FontFamily, FontSize = box.FontSize,
                Padding = box.Padding, BorderThickness = box.BorderThickness,
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                Text = string.Join("\r", System.Linq.Enumerable.Repeat("M", 10))
            };
            var root = (FrameworkElement)box;
            while (root != null && !(root is Page))
                root = VisualTreeHelper.GetParent(root) as FrameworkElement;
            if (root is not Page page || page.Content is not Grid grid) return;
            var canvas = new Canvas { Opacity = 0, IsHitTestVisible = false };
            canvas.Children.Add(sample);
            sample.Loaded += (_, _) =>
            {
                sample.Measure(new Windows.Foundation.Size(300, double.PositiveInfinity));
                // Allow for WinUI rounding the viewport at fractional DPI.
                box.MaxHeight = sample.DesiredSize.Height + 3;
                grid.Children.Remove(canvas);
            };
            grid.Children.Add(canvas);
        }
    }
}
