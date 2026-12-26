using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WinColor = Windows.UI.Color;

namespace DynamicLightingSync;

public partial class Keyboard24View : System.Windows.Controls.UserControl
{
    private readonly List<Border> _columnBorders = new();
    private readonly List<TextBlock> _columnLabels = new();
    private bool _isDragging;

    public bool IsInteractive { get; set; } = true;
    public event Action<int>? ZonePainted;
    public event Action? PaintStrokeEnded;

    public Keyboard24View()
    {
        InitializeComponent();
        BuildKeycapSilhouette();
    }

    public void BuildZones(int lampCount)
    {
        ZoneColumnsGrid.Children.Clear();
        _columnBorders.Clear();
        _columnLabels.Clear();

        int count = Math.Max(1, lampCount);
        ZoneColumnsGrid.Columns = count;

        for (int i = 0; i < count; i++)
        {
            int idx = i;
            var colBorder = new Border
            {
                Margin = new Thickness(1, 0, 1, 0),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1, 0, 1, 2),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(65, 255, 255, 255)),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 26, 34)),
                Cursor = IsInteractive ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            var label = new TextBlock
            {
                Text = $"Z{idx + 1}",
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(System.Windows.Media.Color.FromArgb(180, 241, 245, 249)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 3)
            };
            colBorder.Child = label;

            colBorder.MouseLeftButtonDown += (_, _) =>
            {
                if (!IsInteractive) return;
                _isDragging = true;
                ZonePainted?.Invoke(idx);
            };
            colBorder.MouseEnter += (_, _) =>
            {
                if (!IsInteractive) return;
                if (_isDragging && Mouse.LeftButton == MouseButtonState.Pressed)
                {
                    ZonePainted?.Invoke(idx);
                }
                else
                {
                    _isDragging = false;
                    colBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(220, 56, 189, 248));
                }
            };
            colBorder.MouseLeave += (_, _) =>
            {
                if (IsInteractive)
                    colBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(140, 255, 255, 255));
            };
            colBorder.MouseLeftButtonUp += (_, _) =>
            {
                if (_isDragging)
                {
                    _isDragging = false;
                    PaintStrokeEnded?.Invoke();
                }
            };

            _columnBorders.Add(colBorder);
            _columnLabels.Add(label);
            ZoneColumnsGrid.Children.Add(colBorder);
        }
    }

    public void UpdateColors(IReadOnlyList<System.Windows.Media.Color> colors, IReadOnlyList<bool>? selectedMask = null)
    {
        int n = Math.Min(_columnBorders.Count, colors.Count);
        for (int i = 0; i < n; i++)
        {
            var c = colors[i];
            bool isSelected = selectedMask != null && i < selectedMask.Count && selectedMask[i];
            _columnBorders[i].Background = new SolidColorBrush(
                System.Windows.Media.Color.FromArgb(215, c.R, c.G, c.B));
            _columnBorders[i].BorderBrush = isSelected
                ? new SolidColorBrush(System.Windows.Media.Color.FromArgb(255, 255, 255, 255))
                : new SolidColorBrush(System.Windows.Media.Color.FromArgb(140, c.R, c.G, c.B));
            _columnBorders[i].BorderThickness = isSelected ? new Thickness(1.5, 1.5, 1.5, 2.5) : new Thickness(1, 0, 1, 2);
        }
    }

    public void UpdateLiveColors(WinColor[] frame)
    {
        int n = Math.Min(_columnBorders.Count, frame.Length);
        for (int i = 0; i < n; i++)
        {
            var c = frame[i];
            _columnBorders[i].Background = new SolidColorBrush(
                System.Windows.Media.Color.FromArgb(220, c.R, c.G, c.B));
            _columnBorders[i].BorderBrush = new SolidColorBrush(
                System.Windows.Media.Color.FromArgb(255, c.R, c.G, c.B));
        }
    }

    private void BuildKeycapSilhouette()
    {
        KeycapOverlay.Children.Clear();
        double[][] rowWidths =
        {
            new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.2, 0.3, 1.0, 1.0, 1.0, 1.0 },
            new[] { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 2.0, 0.3, 1.0, 1.0, 1.0, 1.0 },
            new[] { 1.5, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.5, 0.3, 1.0, 1.0, 1.0, 1.0 },
            new[] { 1.8, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 2.2, 0.3, 1.0, 1.0, 1.0, 1.0 },
            new[] { 2.3, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 2.0, 0.3, 1.0, 1.0, 1.0, 1.0, 1.0 },
            new[] { 1.3, 1.1, 1.1, 1.2, 5.4, 1.1, 1.1, 1.0, 1.0, 1.0, 0.3, 2.0, 1.0, 1.0 }
        };

        var keyFill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(145, 11, 13, 18));
        var keyStroke = new SolidColorBrush(System.Windows.Media.Color.FromArgb(115, 255, 255, 255));

        for (int r = 0; r < rowWidths.Length; r++)
        {
            var rowGrid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            var widths = rowWidths[r];
            for (int c = 0; c < widths.Length; c++)
            {
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[c], GridUnitType.Star) });
                if (Math.Abs(widths[c] - 0.3) < 0.01) continue;

                var key = new Border
                {
                    Margin = new Thickness(1.5),
                    CornerRadius = new CornerRadius(3),
                    Background = keyFill,
                    BorderBrush = keyStroke,
                    BorderThickness = new Thickness(0.8)
                };
                Grid.SetColumn(key, c);
                rowGrid.Children.Add(key);
            }
            Grid.SetRow(rowGrid, r);
            KeycapOverlay.Children.Add(rowGrid);
        }
    }
}
