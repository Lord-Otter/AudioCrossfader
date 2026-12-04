using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using WpfColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfPoint = System.Windows.Point;
using WpfImage = System.Windows.Controls.Image;
using WpfCursors = System.Windows.Input.Cursors;
using WpfCursor = System.Windows.Input.Cursor;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace AudioCrossfader.Wpf;

public partial class CustomIconPickerWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const double CropLeft = 155;
    private const double CropTop = 50;
    private const double CropSize = 140;
    private const int VisibleSlots = 6;

    private readonly AppSettings _settings;
    private BitmapSource? _sourceBitmap;
    private double _imgX = CropLeft, _imgY = CropTop, _imgW = CropSize, _imgH = CropSize;

    private bool _draggingImage = false;
    private WpfPoint _dragStart;
    private double _origX, _origY, _origW, _origH;
    private int _savedScrollOffset = 0;

    private readonly (Border Node, int DirX, int DirY)[] _handles = new (Border, int, int)[8];

    public string? SavedIconPath { get; private set; }

    public CustomIconPickerWindow(AppSettings settings, string? initialPath)
    {
        InitializeComponent();
        _settings = settings;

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

        BuildResizeHandles();
        RebuildHistoryGrid();
        RebuildSavedGrid();

        if (!string.IsNullOrWhiteSpace(initialPath) && !initialPath.StartsWith("preset:", StringComparison.OrdinalIgnoreCase) && File.Exists(initialPath))
        {
            LoadImageFile(initialPath);
        }
    }

    private void EnsureImageCoversCropBox()
    {
        if (_sourceBitmap == null) return;

        // If either dimension is smaller than the crop box, snap up while maintaining aspect ratio
        if (_imgW < CropSize || _imgH < CropSize)
        {
            double cx = _imgX + _imgW / 2.0;
            double cy = _imgY + _imgH / 2.0;
            double scale = Math.Max(CropSize / Math.Max(1.0, _imgW), CropSize / Math.Max(1.0, _imgH));
            _imgW *= scale;
            _imgH *= scale;
            _imgX = cx - _imgW / 2.0;
            _imgY = cy - _imgH / 2.0;
        }

        // Clamp position so the image always covers the entire crop box
        if (_imgX > CropLeft) _imgX = CropLeft;
        if (_imgX + _imgW < CropLeft + CropSize) _imgX = (CropLeft + CropSize) - _imgW;
        if (_imgY > CropTop) _imgY = CropTop;
        if (_imgY + _imgH < CropTop + CropSize) _imgY = (CropTop + CropSize) - _imgH;
    }

    private void BuildResizeHandles()
    {
        (int dx, int dy, WpfCursor cur)[] defs =
        {
            (-1, -1, WpfCursors.SizeNWSE), (0, -1, WpfCursors.SizeNS), (1, -1, WpfCursors.SizeNESW),
            (-1,  0, WpfCursors.SizeWE),                               (1,  0, WpfCursors.SizeWE),
            (-1,  1, WpfCursors.SizeNESW), (0,  1, WpfCursors.SizeNS), (1,  1, WpfCursors.SizeNWSE)
        };

        for (int i = 0; i < defs.Length; i++)
        {
            var (dx, dy, cur) = defs[i];
            var node = new Border
            {
                Width = 10, Height = 10,
                CornerRadius = new CornerRadius(5),
                Background = WpfBrushes.White,
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(0, 120, 212)),
                BorderThickness = new Thickness(1.5),
                Cursor = cur,
                Visibility = Visibility.Collapsed
            };

            bool draggingNode = false;
            node.MouseLeftButtonDown += (_, e) =>
            {
                draggingNode = true;
                _dragStart = e.GetPosition(EditorCanvas);
                _origX = _imgX; _origY = _imgY; _origW = _imgW; _origH = _imgH;
                node.CaptureMouse();
                e.Handled = true;
            };
            node.MouseMove += (_, e) =>
            {
                if (!draggingNode || e.LeftButton != MouseButtonState.Pressed) return;
                WpfPoint curPt = e.GetPosition(EditorCanvas);
                double deltaX = curPt.X - _dragStart.X;
                double deltaY = curPt.Y - _dragStart.Y;

                const double minDrag = 24;

                if (dx != 0 && dy != 0)
                {
                    // Corner handle: lock aspect ratio
                    double aspect = _origW / Math.Max(1.0, _origH);
                    double rawW = dx < 0 ? (_origW - deltaX) : (_origW + deltaX);
                    double rawH = dy < 0 ? (_origH - deltaY) : (_origH + deltaY);

                    double scaleW = rawW / Math.Max(1.0, _origW);
                    double scaleH = rawH / Math.Max(1.0, _origH);
                    double scale = Math.Abs(scaleW - 1.0) >= Math.Abs(scaleH - 1.0) ? scaleW : scaleH;

                    double newW = _origW * scale;
                    double newH = _origH * scale;

                    if (newW < minDrag) { newW = minDrag; newH = minDrag / aspect; }
                    if (newH < minDrag) { newH = minDrag; newW = minDrag * aspect; }

                    _imgW = newW;
                    _imgH = newH;
                    _imgX = dx < 0 ? (_origX + (_origW - newW)) : _origX;
                    _imgY = dy < 0 ? (_origY + (_origH - newH)) : _origY;
                }
                else
                {
                    // Side handle: free squash / stretch
                    if (dx < 0)
                    {
                        double newW = Math.Max(minDrag, _origW - deltaX);
                        _imgX = _origX + (_origW - newW);
                        _imgW = newW;
                    }
                    else if (dx > 0)
                    {
                        _imgW = Math.Max(minDrag, _origW + deltaX);
                    }

                    if (dy < 0)
                    {
                        double newH = Math.Max(minDrag, _origH - deltaY);
                        _imgY = _origY + (_origH - newH);
                        _imgH = newH;
                    }
                    else if (dy > 0)
                    {
                        _imgH = Math.Max(minDrag, _origH + deltaY);
                    }
                }

                UpdateImageAndHandlesLayout();
            };
            node.MouseLeftButtonUp += (_, _) =>
            {
                if (draggingNode)
                {
                    draggingNode = false;
                    node.ReleaseMouseCapture();
                    EnsureImageCoversCropBox();
                    UpdateImageAndHandlesLayout();
                }
            };

            _handles[i] = (node, dx, dy);
            HandlesLayer.Children.Add(node);
        }
    }

    private void UpdateImageAndHandlesLayout()
    {
        bool hasImg = _sourceBitmap != null;
        TxtEmptyHint.Visibility = hasImg ? Visibility.Collapsed : Visibility.Visible;
        EditableImage.Visibility = hasImg ? Visibility.Visible : Visibility.Collapsed;

        if (!hasImg)
        {
            foreach (var h in _handles) h.Node.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(EditableImage, _imgX);
        Canvas.SetTop(EditableImage, _imgY);
        EditableImage.Width = _imgW;
        EditableImage.Height = _imgH;

        foreach (var (node, dx, dy) in _handles)
        {
            node.Visibility = Visibility.Visible;
            double nx = dx < 0 ? _imgX : (dx > 0 ? _imgX + _imgW : _imgX + _imgW / 2.0);
            double ny = dy < 0 ? _imgY : (dy > 0 ? _imgY + _imgH : _imgY + _imgH / 2.0);
            Canvas.SetLeft(node, nx - node.Width / 2.0);
            Canvas.SetTop(node, ny - node.Height / 2.0);
        }
    }

    private void LoadImageFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            BitmapSource? loaded = null;

            if (ext == ".exe" || ext == ".dll" || ext == ".ico")
            {
                using var ico = ext == ".ico"
                    ? new System.Drawing.Icon(path, new System.Drawing.Size(256, 256))
                    : System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (ico != null)
                {
                    using var bmp = ico.ToBitmap();
                    loaded = AppIconCache.ToWpfBitmapSource(bmp);
                }
            }
            else
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                loaded = bi;
            }

            if (loaded != null)
            {
                _sourceBitmap = loaded;
                EditableImage.Source = _sourceBitmap;
                ResetImageFit();
            }
        }
        catch { }
    }

    private void ResetImageFit()
    {
        if (_sourceBitmap == null) return;
        double aspect = _sourceBitmap.PixelWidth / (double)Math.Max(1, _sourceBitmap.PixelHeight);
        if (aspect >= 1.0)
        {
            _imgH = CropSize;
            _imgW = CropSize * aspect;
        }
        else
        {
            _imgW = CropSize;
            _imgH = CropSize / aspect;
        }
        _imgX = CropLeft + (CropSize - _imgW) / 2.0;
        _imgY = CropTop + (CropSize - _imgH) / 2.0;
        EnsureImageCoversCropBox();
        UpdateImageAndHandlesLayout();
    }

    private Border CreateIconSlot(string? path, bool isSavedSlot)
    {
        var slot = new Border
        {
            Width = 50, Height = 50,
            Margin = new Thickness(3),
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(WpfColor.FromRgb(32, 32, 35)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(64, 64, 68)),
            BorderThickness = new Thickness(1)
        };

        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            slot.Cursor = WpfCursors.Hand;
            slot.ToolTip = isSavedSlot ? "Left-click: Load  •  Right-click: Remove" : "Left-click: Load  •  Right-click: Save";
            slot.MouseEnter += (_, _) => slot.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(96, 205, 255));
            slot.MouseLeave += (_, _) => slot.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(64, 64, 68));
            slot.MouseLeftButtonUp += (_, _) => LoadImageFile(path);
            slot.MouseRightButtonUp += (_, _) =>
            {
                if (isSavedSlot)
                {
                    _settings.SavedCustomIcons.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
                }
                else if (!_settings.SavedCustomIcons.Any(p => p.Equals(path, StringComparison.OrdinalIgnoreCase)))
                {
                    _settings.SavedCustomIcons.Insert(0, path);
                }
                RebuildSavedGrid();
            };

            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.DecodePixelWidth = 64;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();
                slot.Child = new WpfImage { Source = bi, Width = 40, Height = 40, Stretch = Stretch.Uniform };
            }
            catch { }
        }

        return slot;
    }

    private void RebuildHistoryGrid()
    {
        HistoryGrid.Children.Clear();
        var validHistory = _settings.RecentCustomIcons.Where(File.Exists).Take(VisibleSlots).ToList();

        for (int i = 0; i < VisibleSlots; i++)
        {
            HistoryGrid.Children.Add(CreateIconSlot(i < validHistory.Count ? validHistory[i] : null, isSavedSlot: false));
        }
    }

    private void RebuildSavedGrid()
    {
        SavedGrid.Children.Clear();
        var validSaved = _settings.SavedCustomIcons.Where(File.Exists).ToList();

        int maxOffset = Math.Max(0, validSaved.Count - VisibleSlots);
        _savedScrollOffset = Math.Clamp(_savedScrollOffset, 0, maxOffset);

        for (int i = 0; i < VisibleSlots; i++)
        {
            int idx = _savedScrollOffset + i;
            SavedGrid.Children.Add(CreateIconSlot(idx < validSaved.Count ? validSaved[idx] : null, isSavedSlot: true));
        }

        BtnSavedPrev.Visibility = _savedScrollOffset > 0 ? Visibility.Visible : Visibility.Hidden;
        BtnSavedNext.Visibility = (_savedScrollOffset + VisibleSlots) < validSaved.Count ? Visibility.Visible : Visibility.Hidden;
    }

    private void BtnSavedPrev_Click(object sender, RoutedEventArgs e)
    {
        _savedScrollOffset = Math.Max(0, _savedScrollOffset - 1);
        RebuildSavedGrid();
    }

    private void BtnSavedNext_Click(object sender, RoutedEventArgs e)
    {
        _savedScrollOffset++;
        RebuildSavedGrid();
    }

    private string? RenderAndSaveCurrentIcon()
    {
        if (_sourceBitmap == null) return null;
        EnsureImageCoversCropBox();

        const int outSize = 256;
        double scale = outSize / CropSize;

        var dv = new DrawingVisual();
        using (DrawingContext dc = dv.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, outSize, outSize)));
            dc.DrawImage(_sourceBitmap, new Rect(
                (_imgX - CropLeft) * scale,
                (_imgY - CropTop) * scale,
                _imgW * scale,
                _imgH * scale));
        }

        var rtb = new RenderTargetBitmap(outSize, outSize, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);

        string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CustomIcons");
        Directory.CreateDirectory(dir);
        string outPath = Path.Combine(dir, $"icon_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.png");

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(outPath))
        {
            encoder.Save(fs);
        }

        return outPath;
    }

    private void BtnSaveToLibrary_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? path = RenderAndSaveCurrentIcon();
            if (string.IsNullOrEmpty(path)) return;

            _settings.SavedCustomIcons.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
            _settings.SavedCustomIcons.Insert(0, path);
            _savedScrollOffset = 0;
            RebuildSavedGrid();
        }
        catch { }
    }

    private void EditableImage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_sourceBitmap == null) return;
        _draggingImage = true;
        _dragStart = e.GetPosition(EditorCanvas);
        _origX = _imgX;
        _origY = _imgY;
        EditableImage.CaptureMouse();
        e.Handled = true;
    }

    private void EditableImage_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_draggingImage || e.LeftButton != MouseButtonState.Pressed) return;
        WpfPoint pt = e.GetPosition(EditorCanvas);
        _imgX = _origX + (pt.X - _dragStart.X);
        _imgY = _origY + (pt.Y - _dragStart.Y);
        EnsureImageCoversCropBox();
        UpdateImageAndHandlesLayout();
    }

    private void EditableImage_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingImage)
        {
            _draggingImage = false;
            EditableImage.ReleaseMouseCapture();
            EnsureImageCoversCropBox();
            UpdateImageAndHandlesLayout();
        }
    }

    private void Window_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            string[]? files = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0)
            {
                LoadImageFile(files[0]);
            }
        }
    }

    private void BtnBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Custom Icon Image",
            Filter = "Images & Icons (*.png;*.jpg;*.jpeg;*.bmp;*.ico;*.exe)|*.png;*.jpg;*.jpeg;*.bmp;*.ico;*.exe|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            LoadImageFile(dlg.FileName);
        }
    }

    private void BtnResetFit_Click(object sender, RoutedEventArgs e) => ResetImageFit();

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? outPath = RenderAndSaveCurrentIcon();
            if (string.IsNullOrEmpty(outPath))
            {
                DialogResult = false;
                Close();
                return;
            }

            _settings.RecentCustomIcons.RemoveAll(p => p.Equals(outPath, StringComparison.OrdinalIgnoreCase));
            _settings.RecentCustomIcons.Insert(0, outPath);
            if (_settings.RecentCustomIcons.Count > VisibleSlots)
            {
                _settings.RecentCustomIcons.RemoveRange(VisibleSlots, _settings.RecentCustomIcons.Count - VisibleSlots);
            }

            SavedIconPath = outPath;
            DialogResult = true;
            Close();
        }
        catch
        {
            DialogResult = false;
            Close();
        }
    }
}