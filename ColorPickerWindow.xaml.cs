using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfPoint = System.Windows.Point;
using WpfCursors = System.Windows.Input.Cursors;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace AudioCrossfader.Wpf;

public partial class ColorPickerWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private static readonly string[,] Palette =
    {
        { "#000000", "#1C1C1C", "#393939", "#555555", "#717171", "#8E8E8E", "#AAAAAA", "#C6C6C6", "#E3E4E3", "#FFFFFF" },
        { "#980000", "#FF0000", "#FF9900", "#FFFF00", "#00FF00", "#00FFFF", "#4A86E8", "#0000FF", "#9900FF", "#FF00FF" },
        { "#E6B8AF", "#F4CCCC", "#FCE5CD", "#FFF2CC", "#D9EAD3", "#D0E0E3", "#C9DAF8", "#CFE2F3", "#D9D2E9", "#EAD1DC" },
        { "#DD7E6B", "#EA9999", "#F9CB9C", "#FFE599", "#B6D7A8", "#A2C4C9", "#A4C2F4", "#9FC5E8", "#B4A7D6", "#D5A6BD" },
        { "#CC4125", "#E06666", "#F6B26B", "#FFD966", "#93C47D", "#76A5AF", "#6D9EEB", "#6FA8DC", "#8E7CC3", "#C27BA0" },
        { "#A61C00", "#CC0000", "#E69138", "#F1C232", "#6AA84F", "#45818E", "#3C78D8", "#3D85C6", "#674EA7", "#A64D79" },
        { "#85200C", "#990000", "#B45F06", "#BF9000", "#38761D", "#134F5C", "#1155CC", "#0B5394", "#351C75", "#741B47" },
        { "#5B0F00", "#660000", "#783F04", "#7F6000", "#274E13", "#0C343D", "#1C4587", "#073763", "#20124D", "#4C1130" }
    };

    private readonly AppSettings _settings;
    private readonly WpfColor _initialColor;
    private readonly Action<System.Drawing.Color>? _onLiveColorChanged;

    private double _hue = 200, _sat = 0.8, _val = 0.9;
    private WpfColor _currentColor;
    private bool _suppressEvents = false;
    private bool _draggingSv = false;
    private bool _draggingHue = false;

    public System.Drawing.Color SelectedDrawingColor => System.Drawing.Color.FromArgb(255, _currentColor.R, _currentColor.G, _currentColor.B);
    public string SelectedHex => $"#{_currentColor.R:X2}{_currentColor.G:X2}{_currentColor.B:X2}";

    public ColorPickerWindow(System.Drawing.Color initialColor, AppSettings settings, Action<System.Drawing.Color>? onLiveColorChanged = null)
    {
        InitializeComponent();
        _settings = settings;
        _initialColor = WpfColor.FromRgb(initialColor.R, initialColor.G, initialColor.B);
        _currentColor = _initialColor;
        _onLiveColorChanged = onLiveColorChanged;
        RgbToHsv(_currentColor, out _hue, out _sat, out _val);

        SourceInitialized += (_, _) =>
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                int corners = 2;
                DwmSetWindowAttribute(hwnd, 33, ref corners, sizeof(int));
            }
            catch { }
        };

        Loaded += (_, _) => SyncUiFromColor(updateHex: true);
        PreviewOld.Background = new SolidColorBrush(_initialColor);

        BuildPaletteGrid();
        RebuildHistoryGrid();
        SyncUiFromColor(updateHex: true);
    }

    private void BuildPaletteGrid()
    {
        PaletteHost.Children.Clear();
        for (int r = 0; r < 8; r++)
        {
            var row = new UniformGrid { Columns = 10, Rows = 1, Margin = new Thickness(0, r == 2 ? 7 : (r == 1 ? 4 : 0), 0, 0) };
            for (int c = 0; c < 10; c++)
            {
                string hex = Palette[r, c];
                WpfColor col = ParseHex(hex);
                var cell = new Border
                {
                    Width = 22, Height = 22, Margin = new Thickness(2),
                    CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(col),
                    BorderBrush = new SolidColorBrush(WpfColor.FromArgb(80, 0, 0, 0)),
                    BorderThickness = new Thickness(1),
                    Cursor = WpfCursors.Hand,
                    Tag = hex
                };
                cell.MouseEnter += (_, _) => cell.BorderBrush = WpfBrushes.White;
                cell.MouseLeave += (_, _) => RefreshPaletteSelectionBorders();
                cell.MouseLeftButtonDown += (_, _) => SetColorFromRgb(col, updateHex: true);
                row.Children.Add(cell);
            }
            PaletteHost.Children.Add(row);
        }
    }

    private void RefreshPaletteSelectionBorders()
    {
        string cur = SelectedHex;
        foreach (UniformGrid row in PaletteHost.Children.OfType<UniformGrid>())
        {
            foreach (Border cell in row.Children.OfType<Border>())
            {
                bool sel = string.Equals(cell.Tag as string, cur, StringComparison.OrdinalIgnoreCase);
                cell.BorderBrush = sel ? WpfBrushes.White : new SolidColorBrush(WpfColor.FromArgb(80, 0, 0, 0));
                cell.BorderThickness = new Thickness(sel ? 2 : 1);
            }
        }
    }

    private void RebuildHistoryGrid()
    {
        HistoryGrid.Children.Clear();
        var slots = new List<(string hex, bool pinned)>(20);
        foreach (var p in _settings.PinnedCustomColors) if (slots.Count < 20) slots.Add((p, true));
        foreach (var r in _settings.RecentCustomColors)
            if (slots.Count < 20 && !slots.Any(x => x.hex.Equals(r, StringComparison.OrdinalIgnoreCase)))
                slots.Add((r, false));

        string cur = SelectedHex;
        for (int i = 0; i < 20; i++)
        {
            var cell = new Border
            {
                Width = 22, Height = 22, Margin = new Thickness(2),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1)
            };

            if (i < slots.Count)
            {
                var (hex, isPinned) = slots[i];
                WpfColor c = ParseHex(hex);
                bool isSel = hex.Equals(cur, StringComparison.OrdinalIgnoreCase);
                cell.Background = new SolidColorBrush(c);
                cell.BorderBrush = isSel ? WpfBrushes.White : (isPinned ? new SolidColorBrush(WpfColor.FromRgb(245, 200, 65)) : new SolidColorBrush(WpfColor.FromRgb(85, 85, 85)));
                cell.BorderThickness = new Thickness(isSel ? 2 : 1);
                cell.Cursor = WpfCursors.Hand;
                cell.MouseLeftButtonDown += (_, _) => SetColorFromRgb(c, updateHex: true);
                cell.MouseRightButtonDown += (_, _) => TogglePinForColor(hex);

                if (isPinned)
                {
                    cell.Child = new System.Windows.Shapes.Polygon
                    {
                        Points = new PointCollection
                        {
                            new WpfPoint(0, 0),
                            new WpfPoint(8, 0),
                            new WpfPoint(8, 8)
                        },
                        Fill = new SolidColorBrush(WpfColor.FromRgb(255, 215, 70)),
                        Stroke = new SolidColorBrush(WpfColor.FromArgb(200, 0, 0, 0)),
                        StrokeThickness = 0.8,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        IsHitTestVisible = false
                    };
                }
            }

            if (i < slots.Count)
            {
                var (hex, isPinned) = slots[i];
                WpfColor c = ParseHex(hex);
                bool isSel = hex.Equals(cur, StringComparison.OrdinalIgnoreCase);
                cell.Background = new SolidColorBrush(c);
                cell.BorderBrush = isSel ? WpfBrushes.White : (isPinned ? new SolidColorBrush(WpfColor.FromRgb(245, 200, 65)) : new SolidColorBrush(WpfColor.FromRgb(85, 85, 85)));
                cell.BorderThickness = new Thickness(isSel ? 2 : 1);
                cell.Cursor = WpfCursors.Hand;
                cell.MouseLeftButtonDown += (_, _) => SetColorFromRgb(c, updateHex: true);
                cell.MouseRightButtonDown += (_, _) => TogglePinForColor(hex);
            }
            else
            {
                cell.Background = new SolidColorBrush(WpfColor.FromRgb(33, 33, 35));
                cell.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(58, 58, 60));
            }
            HistoryGrid.Children.Add(cell);
        }
    }

    private void SyncUiFromColor(bool updateHex)
    {
        _suppressEvents = true;
        SldR.Value = _currentColor.R; TxtR.Text = _currentColor.R.ToString();
        SldG.Value = _currentColor.G; TxtG.Text = _currentColor.G.ToString();
        SldB.Value = _currentColor.B; TxtB.Text = _currentColor.B.ToString();
        if (updateHex) TxtHex.Text = SelectedHex;
        _suppressEvents = false;

        SvHueRect.Fill = new SolidColorBrush(HsvToRgb(_hue, 1, 1));
        PreviewNew.Background = new SolidColorBrush(_currentColor);

        if (SvBox.ActualWidth > 0 && SvBox.ActualHeight > 0)
        {
            Canvas.SetLeft(SvThumb, _sat * SvBox.ActualWidth - 6);
            Canvas.SetTop(SvThumb, (1.0 - _val) * SvBox.ActualHeight - 6);
        }
        if (HueBar.ActualHeight > 0)
        {
            Canvas.SetTop(HueThumb, Math.Clamp((_hue / 360.0) * HueBar.ActualHeight - 3, 0, HueBar.ActualHeight - 6));
        }

        bool isPinned = _settings.PinnedCustomColors.Any(c => c.Equals(SelectedHex, StringComparison.OrdinalIgnoreCase));
        BtnPinToggle.Content = isPinned ? "Unpin" : "Pin";

        RefreshPaletteSelectionBorders();
        RebuildHistoryGrid();
        _onLiveColorChanged?.Invoke(SelectedDrawingColor);
    }

    private void SetColorFromRgb(WpfColor c, bool updateHex)
    {
        _currentColor = c;
        RgbToHsv(c, out _hue, out _sat, out _val);
        SyncUiFromColor(updateHex);
    }

    private void UpdateSv(WpfPoint pt)
    {
        if (SvBox.ActualWidth <= 0 || SvBox.ActualHeight <= 0) return;
        _sat = Math.Clamp(pt.X / SvBox.ActualWidth, 0, 1);
        _val = Math.Clamp(1.0 - (pt.Y / SvBox.ActualHeight), 0, 1);
        _currentColor = HsvToRgb(_hue, _sat, _val);
        SyncUiFromColor(updateHex: true);
    }

    private void UpdateHue(double y)
    {
        if (HueBar.ActualHeight <= 0) return;
        _hue = Math.Clamp((y / HueBar.ActualHeight) * 360.0, 0, 359.9);
        _currentColor = HsvToRgb(_hue, _sat, _val);
        SyncUiFromColor(updateHex: true);
    }

    private void SvBox_MouseDown(object sender, MouseButtonEventArgs e) { _draggingSv = true; SvBox.CaptureMouse(); UpdateSv(e.GetPosition(SvBox)); }
    private void SvBox_MouseMove(object sender, WpfMouseEventArgs e) { if (_draggingSv && e.LeftButton == MouseButtonState.Pressed) UpdateSv(e.GetPosition(SvBox)); }
    private void SvBox_MouseUp(object sender, MouseButtonEventArgs e) { if (_draggingSv) { _draggingSv = false; SvBox.ReleaseMouseCapture(); } }

    private void HueBar_MouseDown(object sender, MouseButtonEventArgs e) { _draggingHue = true; HueBar.CaptureMouse(); UpdateHue(e.GetPosition(HueBar).Y); }
    private void HueBar_MouseMove(object sender, WpfMouseEventArgs e) { if (_draggingHue && e.LeftButton == MouseButtonState.Pressed) UpdateHue(e.GetPosition(HueBar).Y); }
    private void HueBar_MouseUp(object sender, MouseButtonEventArgs e) { if (_draggingHue) { _draggingHue = false; HueBar.ReleaseMouseCapture(); } }

    private void RgbSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents) return;
        SetColorFromRgb(WpfColor.FromRgb((byte)SldR.Value, (byte)SldG.Value, (byte)SldB.Value), updateHex: true);
    }

    private void RgbText_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (byte.TryParse(TxtR.Text, out byte r) && byte.TryParse(TxtG.Text, out byte g) && byte.TryParse(TxtB.Text, out byte b))
            SetColorFromRgb(WpfColor.FromRgb(r, g, b), updateHex: true);
    }

    private void TxtHex_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEvents) return;
        string raw = (TxtHex.Text ?? "").Trim();
        if (!raw.StartsWith("#")) raw = "#" + raw;
        if (raw.Length == 7)
        {
            try { SetColorFromRgb(ParseHex(raw), updateHex: false); } catch { }
        }
    }

    private void PreviewOld_Click(object sender, MouseButtonEventArgs e) => SetColorFromRgb(_initialColor, updateHex: true);
    private void BtnPinToggle_Click(object sender, RoutedEventArgs e) => TogglePinForColor(SelectedHex);

    private void TogglePinForColor(string hex)
    {
        string norm = hex.Trim().ToUpperInvariant();
        if (!norm.StartsWith("#")) norm = "#" + norm;
        int idx = _settings.PinnedCustomColors.FindIndex(c => c.Equals(norm, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            _settings.PinnedCustomColors.RemoveAt(idx);
            _settings.RecentCustomColors.RemoveAll(c => c.Equals(norm, StringComparison.OrdinalIgnoreCase));
            _settings.RecentCustomColors.Insert(0, norm);
        }
        else
        {
            _settings.RecentCustomColors.RemoveAll(c => c.Equals(norm, StringComparison.OrdinalIgnoreCase));
            if (_settings.PinnedCustomColors.Count >= 20) _settings.PinnedCustomColors.RemoveAt(19);
            _settings.PinnedCustomColors.Add(norm);
        }
        SyncUiFromColor(updateHex: false);
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; Close(); }
    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        _settings.RecordCustomColorHistory(SelectedHex);
        DialogResult = true;
        Close();
    }

    private static WpfColor ParseHex(string hex)
    {
        var c = System.Drawing.ColorTranslator.FromHtml(hex);
        return WpfColor.FromRgb(c.R, c.G, c.B);
    }

    private static void RgbToHsv(WpfColor c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        h = 0;
        if (d > 0.0001)
        {
            if (max == r) h = 60.0 * (((g - b) / d) % 6.0);
            else if (max == g) h = 60.0 * (((b - r) / d) + 2.0);
            else h = 60.0 * (((r - g) / d) + 4.0);
            if (h < 0) h += 360.0;
        }
        s = max <= 0.0001 ? 0 : d / max;
        v = max;
    }

    private static WpfColor HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        double c = v * s, x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0)), m = v - c;
        double r1, g1, b1;
        if (h < 60) (r1, g1, b1) = (c, x, 0);
        else if (h < 120) (r1, g1, b1) = (x, c, 0);
        else if (h < 180) (r1, g1, b1) = (0, c, x);
        else if (h < 240) (r1, g1, b1) = (0, x, c);
        else if (h < 300) (r1, g1, b1) = (x, 0, c);
        else (r1, g1, b1) = (c, 0, x);
        return WpfColor.FromRgb(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255), 0, 255));
    }
}