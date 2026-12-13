using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace AudioCrossfader.Wpf;

public partial class CrossfadeOverlayWindow : Window
{
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    internal static readonly WpfColor DefaultDarkGrey = WpfColor.FromRgb(24, 24, 28);
    internal WpfColor BackdropCharcoal => ParseOverlayColor(_settings.CarouselBackdropColor, WpfColor.FromRgb(15, 15, 18));

    private sealed class OverlayRenderHost : FrameworkElement
    {
        private readonly CrossfadeOverlayWindow _owner;
        public OverlayRenderHost(CrossfadeOverlayWindow owner)
        {
            _owner = owner;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            _owner.RenderScene(dc);
        }
    }

    private readonly OverlayRenderHost _renderHost;
    private readonly Stopwatch _frameClock = Stopwatch.StartNew();
    private double _lastFrameTimeMs = 0;
    private double _nextRenderTimeMs = 0;
    private bool _needsRedraw = true;
    private bool _isRenderingHooked = false;

    internal string _app1Label;
    internal string _app2Label;
    internal string _rawSource1;
    internal string _rawSource2;
    internal string _color1Hex;
    internal string _color2Hex;
    internal AppSettings _settings;
    internal float _app1Vol = 1f;
    internal float _app2Vol = 1f;
    internal int _muteState = 0;

    internal WpfColor _renderedBgLeft = DefaultDarkGrey;
    internal WpfColor _renderedBgRight = DefaultDarkGrey;
    internal WpfColor _renderedBar1 = WpfColor.FromRgb(0, 168, 255);
    internal WpfColor _renderedBar2 = WpfColor.FromRgb(0, 168, 255);

    internal List<CycleDisplayItem> _cycleItems = new();
    internal int _cycleActiveIndex = 0;
    internal double _cycleCountdownMs = 0;
    internal float _wheelExpansion = 0f;
    internal float _wheelScrollOffset = 0f;
    internal float _neighborPreviewVisibility = 0f;

    internal float _compactTransitionProgress = 0f;
    internal int _compactTransitionDir = 1;
    internal CycleDisplayItem _outgoingCompactItem;
    internal bool _hasOutgoingCompactItem = false;

    internal ICarouselStyle? _activeCarouselStyle;
    internal double _stationaryCardOffsetY = 0;
    internal double _masterOpacity = 0.0;

    private double _displayCountdownMs = 0;
    private double _totalDurationMs = 2500;
    private bool _isFadingOut = false;
    private bool _pinnedBySettings = false;
    internal bool _suppressCarousel = false;

    private readonly string? _targetDeviceName;
    private string _assignedPosition;
    private IntPtr _hwnd = IntPtr.Zero;

    public bool IsFadedOut => _masterOpacity <= 0.001;

    internal delegate void WideCardDrawer(
        DrawingContext dc,
        CycleDisplayItem item,
        bool isActiveSlot,
        float signedVisualOffset,
        Rect heroCardRect,
        double baseH,
        double scale);

    public CrossfadeOverlayWindow(
        string app1,
        string app2,
        AppSettings settings,
        string? targetDeviceName = null,
        string? assignedPosition = null,
        bool openCarouselOnInit = false)
    {
        InitializeComponent();

        _app1Label = app1;
        _app2Label = app2;
        _rawSource1 = settings.Source1;
        _rawSource2 = settings.Source2;
        _color1Hex = settings.Source1Color;
        _color2Hex = settings.Source2Color;
        _settings = settings.Clone();
        _targetDeviceName = targetDeviceName;
        _assignedPosition = assignedPosition ?? settings.OverlayPosition;
        _activeCarouselStyle = CarouselStyleRegistry.Resolve(_settings.CarouselMotionStyle, _settings.CarouselMode);

        _renderHost = new OverlayRenderHost(this);
        RootHost.Children.Add(_renderHost);

        _totalDurationMs = Math.Max(500, _settings.PopupDurationMs);
        _displayCountdownMs = _totalDurationMs;
        SnapInterpolatedColorsImmediate();

        SyncCycleItemsFromSettings(_settings, out int activeIdx);
        _cycleActiveIndex = activeIdx;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
            SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            UpdateFixedCanvasGeometry();
            EnsureTopMost();
        };

        Closed += (_, _) => StopRenderLoop();

        if (openCarouselOnInit && _cycleItems.Count > 1)
        {
            _cycleCountdownMs = _totalDurationMs;
            if (CarouselStyleStateMachine.IsWideCarousel(_activeCarouselStyle))
            {
                _wheelExpansion = 0.05f;
            }
        }

        UpdateFixedCanvasGeometry();
        StartRenderLoop();
    }

    private void StartRenderLoop()
    {
        if (_isRenderingHooked) return;
        _isRenderingHooked = true;
        _lastFrameTimeMs = _frameClock.Elapsed.TotalMilliseconds;
        CompositionTarget.Rendering += OnCompositionRendering;
    }

    private void StopRenderLoop()
    {
        if (!_isRenderingHooked) return;
        _isRenderingHooked = false;
        CompositionTarget.Rendering -= OnCompositionRendering;
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        double nowMs = _frameClock.Elapsed.TotalMilliseconds;

        int maxFps = _settings.OverlayMaxFps;
        if (maxFps > 0)
        {
            double intervalMs = 1000.0 / maxFps;
            if (nowMs + 2.5 < _nextRenderTimeMs)
                return;

            _nextRenderTimeMs += intervalMs;
            if (_nextRenderTimeMs < nowMs - intervalMs)
                _nextRenderTimeMs = nowMs + intervalMs;
        }

        double dtMs = Math.Clamp(nowMs - _lastFrameTimeMs, 1.0, 100.0);
        _lastFrameTimeMs = nowMs;
        double dtFactor = dtMs / 16.0;

        float prevExp = _wheelExpansion;
        float prevScroll = _wheelScrollOffset;
        float prevPreview = _neighborPreviewVisibility;
        float prevCompact = _compactTransitionProgress;
        double prevOpacity = _masterOpacity;
        WpfColor prevBgL = _renderedBgLeft, prevBgR = _renderedBgRight;

        if (_pinnedBySettings)
        {
            _isFadingOut = false;
            _displayCountdownMs = _totalDurationMs;
        }

        if (_cycleCountdownMs > 0)
            _cycleCountdownMs = Math.Max(0, _cycleCountdownMs - dtMs);

        _activeCarouselStyle = CarouselStyleRegistry.Resolve(_settings.CarouselMotionStyle, _settings.CarouselMode);
        bool isWideStyle = CarouselStyleStateMachine.IsWideCarousel(_activeCarouselStyle);
        bool wideCarouselAllowed = !_suppressCarousel && isWideStyle && _cycleItems.Count > 1;
        float targetExpansion = (wideCarouselAllowed && _cycleCountdownMs > 0) ? 1.0f : 0.0f;

        string previewMode = _settings.NeighborPreviewVisibility ?? "While Switching";
        float targetPreviewVis = (_suppressCarousel || _cycleItems.Count <= 1 || previewMode == "Off")
            ? 0f
            : (previewMode == "Always" ? 1f : (_cycleCountdownMs > 0 ? 1f : 0f));

        int rawOpenSpeed = Math.Clamp(_settings.CarouselOpenSpeed, 5, 100);
        int rawScrollSpeed = Math.Clamp(_settings.CarouselAnimationSpeed, 5, 100);
        bool isInstant = CarouselStyleStateMachine.IsInstantCut(_activeCarouselStyle);

        if (!_settings.EnableCarouselAnimation || isInstant || rawOpenSpeed >= 100)
        {
            _wheelExpansion = targetExpansion;
            _neighborPreviewVisibility = targetPreviewVis;
        }
        else
        {
            float oSpeed = rawOpenSpeed / 100.0f;
            float openLerp = 1f - MathF.Pow(1f - Math.Clamp(oSpeed * 0.65f, 0.04f, 0.88f), (float)dtFactor);

            if (Math.Abs(targetExpansion - _wheelExpansion) > 0.003f)
                _wheelExpansion += (targetExpansion - _wheelExpansion) * openLerp;
            else
                _wheelExpansion = targetExpansion;

            if (Math.Abs(targetPreviewVis - _neighborPreviewVisibility) > 0.004f)
                _neighborPreviewVisibility += (targetPreviewVis - _neighborPreviewVisibility) * openLerp;
            else
                _neighborPreviewVisibility = targetPreviewVis;
        }

        if (!_settings.EnableCarouselAnimation || isInstant || rawScrollSpeed >= 100)
        {
            _wheelScrollOffset = 0f;
            _compactTransitionProgress = 0f;
        }
        else
        {
            float sSpeed = rawScrollSpeed / 100.0f;
            float scrollLerp = Math.Clamp(sSpeed * 0.65f, 0.04f, 0.88f);

            if (Math.Abs(_wheelScrollOffset) > 0.004f)
                _wheelScrollOffset *= MathF.Pow(1.0f - Math.Clamp(scrollLerp * 0.82f, 0.05f, 0.85f), (float)dtFactor);
            else
                _wheelScrollOffset = 0f;

            if (_compactTransitionProgress > 0.002f)
            {
                float step = Math.Clamp(0.015f + sSpeed * 0.165f, 0.022f, 0.18f) * (float)dtFactor;
                _compactTransitionProgress = Math.Max(0f, _compactTransitionProgress - step);
            }
            else
            {
                _compactTransitionProgress = 0f;
            }
        }

        StepColorInterpolations(dtFactor);

        if (!_isFadingOut)
        {
            if (_masterOpacity < 1.0)
                _masterOpacity = Math.Min(1.0, _masterOpacity + 0.22 * dtFactor);

            if (!_pinnedBySettings && _displayCountdownMs > 0)
            {
                _displayCountdownMs -= dtMs;
                if (_displayCountdownMs <= 0) _isFadingOut = true;
            }
        }
        else
        {
            if (_masterOpacity > 0.0)
            {
                _masterOpacity = Math.Max(0.0, _masterOpacity - 0.12 * dtFactor);
            }
            else
            {
                _masterOpacity = 0.0;
                _wheelExpansion = 0f;
                _neighborPreviewVisibility = 0f;
                _compactTransitionProgress = 0f;
                _cycleCountdownMs = 0;
                _renderHost.InvalidateVisual();
                StopRenderLoop();
                return;
            }
        }

        bool visualChanged = _needsRedraw
            || Math.Abs(_wheelExpansion - prevExp) > 0.0005f
            || Math.Abs(_wheelScrollOffset - prevScroll) > 0.0005f
            || Math.Abs(_neighborPreviewVisibility - prevPreview) > 0.0005f
            || Math.Abs(_compactTransitionProgress - prevCompact) > 0.0005f
            || Math.Abs(_masterOpacity - prevOpacity) > 0.0005
            || _renderedBgLeft != prevBgL
            || _renderedBgRight != prevBgR;

        if (visualChanged)
        {
            _needsRedraw = false;
            _renderHost.InvalidateVisual();
        }
    }

    private void EnsureTopMost()
    {
        if (_hwnd != IntPtr.Zero)
        {
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }

    private System.Windows.Forms.Screen ResolveTargetScreen()
    {
        var targetScreen = System.Windows.Forms.Screen.PrimaryScreen ?? System.Windows.Forms.Screen.AllScreens[0];
        if (!string.IsNullOrEmpty(_targetDeviceName))
        {
            var matched = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s =>
                s.DeviceName.Equals(_targetDeviceName, StringComparison.OrdinalIgnoreCase));
            if (matched != null) targetScreen = matched;
        }
        else if (_settings.FollowActiveMonitor)
        {
            try
            {
                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd != IntPtr.Zero) targetScreen = System.Windows.Forms.Screen.FromHandle(fgHwnd);
            }
            catch { }
        }
        return targetScreen;
    }

    private void UpdateFixedCanvasGeometry()
    {
        double baseW = Math.Max(120, _settings.OverlayWidth);
        double baseH = Math.Max(50, _settings.OverlayHeight);

        double maxWing = Math.Ceiling(baseH * 1.36) + 18;
        double totalH = baseH + (maxWing * 2);
        double canvasW = baseW + 124;

        var targetScreen = ResolveTargetScreen();
        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        double scrLeft = targetScreen.Bounds.Left / scaleX;
        double scrTop = targetScreen.Bounds.Top / scaleY;
        double scrWidth = targetScreen.Bounds.Width / scaleX;
        double scrHeight = targetScreen.Bounds.Height / scaleY;
        double scrRight = scrLeft + scrWidth;
        double scrBottom = scrTop + scrHeight;

        string effectivePos = !string.IsNullOrEmpty(_assignedPosition) ? _assignedPosition : _settings.OverlayPosition;
        double baseX = scrLeft + (scrWidth - canvasW) / 2.0;
        double bottomSafeY = scrBottom - baseH - maxWing + 25;
        double topSafeY = scrTop + maxWing - 25;
        double baseY = bottomSafeY;

        switch (effectivePos)
        {
            case "Top Center":
                baseX = scrLeft + (scrWidth - canvasW) / 2.0; baseY = topSafeY; break;
            case "Bottom Right":
                baseX = scrRight - canvasW - 20; baseY = bottomSafeY; break;
            case "Bottom Left":
                baseX = scrLeft + 20; baseY = bottomSafeY; break;
            case "Top Right":
                baseX = scrRight - canvasW - 20; baseY = topSafeY; break;
            case "Top Left":
                baseX = scrLeft + 20; baseY = topSafeY; break;
            case "Bottom Center":
            default:
                baseX = scrLeft + (scrWidth - canvasW) / 2.0; baseY = bottomSafeY; break;
        }

        double desiredTop = baseY - maxWing;
        double clampedTop = Math.Clamp(desiredTop, scrTop + 8, scrBottom - baseH);
        _stationaryCardOffsetY = maxWing;

        Left = baseX;
        Top = clampedTop;
        Width = canvasW;
        Height = totalH;
    }

    // ==================== PUBLIC API (CALLED BY WORKER) ====================

    public void ApplyLivePreviewSettings(AppSettings newSettings, bool pinnedWhileSettingsOpen, bool forcePopup, bool animateTransition = true)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            _settings = newSettings.Clone();
            _pinnedBySettings = pinnedWhileSettingsOpen;
            _totalDurationMs = Math.Max(500, _settings.PopupDurationMs);
            _color1Hex = _settings.Source1Color;
            _color2Hex = _settings.Source2Color;
            _rawSource1 = _settings.Source1;
            _rawSource2 = _settings.Source2;
            _app1Label = AudioCrossfaderWorker.GetResolvedLabel(_rawSource1);
            _app2Label = AudioCrossfaderWorker.GetResolvedLabel(_rawSource2);

            SyncCycleItemsFromSettings(_settings, out int activeIdx);
            _cycleActiveIndex = activeIdx;
            _activeCarouselStyle = CarouselStyleRegistry.Resolve(_settings.CarouselMotionStyle, _settings.CarouselMode);

            UpdateFixedCanvasGeometry();

            if (!animateTransition)
            {
                SnapInterpolatedColorsImmediate();
                string previewMode = _settings.NeighborPreviewVisibility ?? "While Switching";
                _neighborPreviewVisibility = (_suppressCarousel || _cycleItems.Count <= 1 || previewMode == "Off")
                    ? 0f
                    : (previewMode == "Always" ? 1f : (_cycleCountdownMs > 0 ? 1f : 0f));

                if (_cycleCountdownMs <= 0)
                {
                    _wheelExpansion = 0f;
                    _compactTransitionProgress = 0f;
                }
            }

            if (forcePopup || _pinnedBySettings)
            {
                _displayCountdownMs = _totalDurationMs;
                if (_cycleItems.Count > 1)
                {
                    _cycleCountdownMs = _totalDurationMs;
                    if (forcePopup && animateTransition && !CarouselStyleStateMachine.IsWideCarousel(_activeCarouselStyle) && !CarouselStyleStateMachine.IsInstantCut(_activeCarouselStyle))
                    {
                        int prevIdx = (_cycleActiveIndex - 1 + _cycleItems.Count) % _cycleItems.Count;
                        _outgoingCompactItem = _cycleItems[prevIdx];
                        _hasOutgoingCompactItem = true;
                        _compactTransitionDir = 1;
                        _compactTransitionProgress = 1.0f;
                    }
                }
                _isFadingOut = false;
                EnsureTopMost();
                StartRenderLoop();
            }
            _needsRedraw = true;
            _renderHost.InvalidateVisual();
        });
    }

    public void TriggerCycleWheel(List<CycleDisplayItem> items, int activeIndex, int stepDirection)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            _suppressCarousel = false;
            var newList = items ?? new List<CycleDisplayItem>();
            int newActive = Math.Max(0, activeIndex);

            if (newList.Count > 1)
            {
                int prevIdx = ((newActive - stepDirection) % newList.Count + newList.Count) % newList.Count;
                _outgoingCompactItem = newList[prevIdx];
                _hasOutgoingCompactItem = true;
            }
            else
            {
                _hasOutgoingCompactItem = false;
            }

            if (newActive >= 0 && newActive < newList.Count)
            {
                var activeItem = newList[newActive];
                _app1Label = activeItem.Label1;
                _app2Label = activeItem.Label2;
                _rawSource1 = activeItem.RawSource1;
                _rawSource2 = activeItem.RawSource2;
                _color1Hex = activeItem.Color1Hex;
                _color2Hex = activeItem.Color2Hex;
            }

            _cycleItems = newList;
            _cycleActiveIndex = newActive;
            _cycleCountdownMs = Math.Max(1650, _totalDurationMs * 0.85);
            _displayCountdownMs = Math.Max(_displayCountdownMs, _cycleCountdownMs + 250);
            _isFadingOut = false;

            float scrollSign = _settings.InvertCarouselScroll ? -1.0f : 1.0f;
            _wheelScrollOffset = (stepDirection >= 0 ? 1.0f : -1.0f) * scrollSign;
            _compactTransitionDir = (stepDirection >= 0 ? 1 : -1) * (_settings.InvertCarouselScroll ? -1 : 1);
            _activeCarouselStyle = CarouselStyleRegistry.Resolve(_settings.CarouselMotionStyle, _settings.CarouselMode);

            bool isNoneMode = string.Equals(_settings.CarouselMode, "None", StringComparison.OrdinalIgnoreCase);
            _compactTransitionProgress = (!isNoneMode && _settings.EnableCarouselAnimation && !CarouselStyleStateMachine.IsInstantCut(_activeCarouselStyle))
                ? 1.0f
                : 0.0f;

            UpdateFixedCanvasGeometry();
            EnsureTopMost();
            StartRenderLoop();
            _needsRedraw = true;
            _renderHost.InvalidateVisual();
        });
    }

    public void UpdateDynamicOverlay(
        string label1, string label2, string rawSource1, string rawSource2,
        string color1Hex, string color2Hex, float app1Vol, float app2Vol,
        int muteState, bool forceShow, bool suppressCarousel = false)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            _app1Label = label1;
            _app2Label = label2;
            _rawSource1 = rawSource1;
            _rawSource2 = rawSource2;
            _color1Hex = color1Hex;
            _color2Hex = color2Hex;
            _app1Vol = app1Vol;
            _app2Vol = app2Vol;
            _muteState = muteState;
            _suppressCarousel = suppressCarousel;

            if (suppressCarousel)
            {
                _cycleCountdownMs = 0;
                _wheelExpansion = 0f;
                _wheelScrollOffset = 0f;
                _compactTransitionProgress = 0f;
            }

            if (forceShow)
            {
                if (_masterOpacity <= 0.01)
                {
                    string previewMode = _settings.NeighborPreviewVisibility ?? "While Switching";
                    _neighborPreviewVisibility = (_suppressCarousel || _cycleItems.Count <= 1 || previewMode == "Off")
                        ? 0f
                        : (previewMode == "Always" ? 1f : (_cycleCountdownMs > 0 ? 1f : 0f));
                }

                _displayCountdownMs = _totalDurationMs;
                _isFadingOut = false;
                UpdateFixedCanvasGeometry();
                EnsureTopMost();
                StartRenderLoop();
            }

            if (_masterOpacity > 0.0)
            {
                _needsRedraw = true;
                StartRenderLoop();
            }
                
        });
    }

    // ==================== CORE RENDERING ====================

    private void RenderScene(DrawingContext dc)
    {
        if (_masterOpacity <= 0.005) return;

        double maxOpacity = Math.Clamp(_settings.OverlayOpacity, 10, 100) / 100.0;
        double effectiveOpacity = Math.Clamp(_masterOpacity * maxOpacity, 0.0, 1.0);
        if (effectiveOpacity <= 0.005) return;

        dc.PushOpacity(effectiveOpacity);

        double baseW = Math.Max(120, _settings.OverlayWidth);
        double baseH = Math.Max(50, _settings.OverlayHeight);
        double scale = Math.Clamp(baseH / 80.0, 0.5, 5.0);

        double heroX = (ActualWidth - baseW) / 2.0;
        Rect heroRect = new Rect(heroX, _stationaryCardOffsetY, baseW, baseH);

        if (string.Equals(_settings.CarouselMode, "None", StringComparison.OrdinalIgnoreCase))
        {
            DrawStandardHeroCard(dc, heroRect, scale);
            dc.Pop();
            return;
        }

        _activeCarouselStyle = CarouselStyleRegistry.Resolve(_settings.CarouselMotionStyle, _settings.CarouselMode);
        bool isWideStyle = CarouselStyleStateMachine.IsWideCarousel(_activeCarouselStyle);
        bool isCompactStyle = CarouselStyleStateMachine.IsCompactCarousel(_activeCarouselStyle);
        bool drawsOwnPreviews = (_activeCarouselStyle?.DrawsOwnNeighborPreviews ?? false) &&
                                _compactTransitionProgress > 0.005f && _hasOutgoingCompactItem;

        bool alwaysShowFullPreviews = isWideStyle &&
            string.Equals(_settings.NeighborPreviewVisibility, "Always", StringComparison.OrdinalIgnoreCase) &&
            !_suppressCarousel && _cycleItems.Count > 1;

        if (isWideStyle && !_suppressCarousel && _cycleItems.Count > 1 && (_wheelExpansion > 0.01f || alwaysShowFullPreviews))
        {
            if (_wheelExpansion > 0.01f)
            {
                Rect containerRect = GetCarouselContainerRect(baseW, baseH, scale);
                double containerRadius = GetWin11CornerRadius(scale, large: true);
                var containerGeo = new RectangleGeometry(containerRect, containerRadius, containerRadius);

                if (_settings.CarouselBackgroundEnabled)
                {
                    byte backdropAlpha = (byte)Math.Clamp(242 * _wheelExpansion, 0, 242);
                    dc.DrawGeometry(new SolidColorBrush(WithAlpha(BackdropCharcoal, backdropAlpha)), null, containerGeo);
                }

                dc.PushClip(containerGeo);
                _activeCarouselStyle?.Render(this, dc, heroRect, baseH, scale);
                dc.Pop();

                if (_settings.CarouselBackgroundEnabled)
                {
                    var pen = new WpfPen(new SolidColorBrush(WpfColor.FromArgb((byte)(85 * _wheelExpansion), 255, 255, 255)), 1.3);
                    dc.DrawGeometry(null, pen, containerGeo);
                }
            }
            else
            {
                DrawCompactTopBottomPreviewBoxes(dc, heroRect, scale, 1.0);
                DrawStandardHeroCard(dc, heroRect, scale);
            }
            dc.Pop();
            return;
        }

        if (isCompactStyle)
        {
            if (_neighborPreviewVisibility > 0.01f && !drawsOwnPreviews && _cycleItems.Count > 1)
                DrawCompactTopBottomPreviewBoxes(dc, heroRect, scale, _neighborPreviewVisibility);

            if (_compactTransitionProgress > 0.005f && _hasOutgoingCompactItem)
                _activeCarouselStyle?.Render(this, dc, heroRect, baseH, scale);
            else
                DrawStandardHeroCard(dc, heroRect, scale);

            dc.Pop();
            return;
        }

        if (_neighborPreviewVisibility > 0.01f && !drawsOwnPreviews && _cycleItems.Count > 1)
            DrawMinimalSidePreviewBoxes(dc, heroRect, scale, _neighborPreviewVisibility);

        if (_compactTransitionProgress > 0.005f && _hasOutgoingCompactItem)
            _activeCarouselStyle?.Render(this, dc, heroRect, baseH, scale);
        else
            DrawStandardHeroCard(dc, heroRect, scale);

        dc.Pop();
    }

    // ==================== SHARED DRAWING HELPERS ====================

    internal static double GetWin11CornerRadius(double scale, bool large = false) =>
        Math.Clamp((large ? 16.0 : 8.0) * scale, 6.0, 20.0);

    internal static WpfColor WithAlpha(WpfColor c, byte alpha) => WpfColor.FromArgb(alpha, c.R, c.G, c.B);

    internal static WpfColor ColorLerp(WpfColor from, WpfColor to, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return WpfColor.FromArgb(
            (byte)Math.Clamp(Math.Round(from.A + (to.A - from.A) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(from.R + (to.R - from.R) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(from.G + (to.G - from.G) * t), 0, 255),
            (byte)Math.Clamp(Math.Round(from.B + (to.B - from.B) * t), 0, 255));
    }

    internal static WpfColor EnsureReadableBackdrop(WpfColor c) => c;

    internal static WpfColor ParseOverlayColor(string hex, WpfColor fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex))
            {
                var c = System.Drawing.ColorTranslator.FromHtml(hex);
                return WpfColor.FromRgb(c.R, c.G, c.B);
            }
        }
        catch { }
        return fallback;
    }

    internal (WpfColor targetLeft, WpfColor targetRight) ComputeItemHeroColors(string c1Hex, string c2Hex, bool isSingleSource)
    {
        if (!_settings.UseSourceBackgroundColors) return (DefaultDarkGrey, DefaultDarkGrey);

        bool app1Muted = (_muteState == 2 || _muteState == 3);
        bool app2Muted = (_muteState == 1 || _muteState == 3);

        WpfColor rawC1 = ParseOverlayColor(c1Hex, WpfColor.FromRgb(27, 59, 90));
        double effVol1 = app1Muted ? 0.0 : Math.Clamp(_app1Vol, 0f, 1f);
        WpfColor effectiveC1 = EnsureReadableBackdrop(_settings.FadeBgColorWithVolume ? ColorLerp(DefaultDarkGrey, rawC1, effVol1) : rawC1);

        if (isSingleSource) return (effectiveC1, effectiveC1);

        WpfColor rawC2 = ParseOverlayColor(c2Hex, WpfColor.FromRgb(74, 32, 64));
        double effVol2 = app2Muted ? 0.0 : Math.Clamp(_app2Vol, 0f, 1f);
        WpfColor effectiveC2 = EnsureReadableBackdrop(_settings.FadeBgColorWithVolume ? ColorLerp(DefaultDarkGrey, rawC2, effVol2) : rawC2);

        return (effectiveC1, effectiveC2);
    }

    private void SnapInterpolatedColorsImmediate()
    {
        var unmuted = ParseOverlayColor(_settings.UnmutedColor, WpfColor.FromRgb(0, 168, 255));
        var muted = ParseOverlayColor(_settings.MutedColor, WpfColor.FromRgb(255, 71, 87));
        _renderedBar1 = (_muteState == 2 || _muteState == 3) ? muted : unmuted;
        _renderedBar2 = (_muteState == 1 || _muteState == 3) ? muted : unmuted;
        (_renderedBgLeft, _renderedBgRight) = ComputeItemHeroColors(_color1Hex, _color2Hex, string.IsNullOrEmpty(_rawSource2));
    }

    private void StepColorInterpolations(double dtFactor)
    {
        var unmuted = ParseOverlayColor(_settings.UnmutedColor, WpfColor.FromRgb(0, 168, 255));
        var muted = ParseOverlayColor(_settings.MutedColor, WpfColor.FromRgb(255, 71, 87));
        var (targetLeft, targetRight) = ComputeItemHeroColors(_color1Hex, _color2Hex, string.IsNullOrEmpty(_rawSource2));
        double cLerp = _settings.EnableInterpolation
            ? Math.Clamp(1.0 - Math.Pow(1.0 - 0.55, dtFactor), 0.12, 1.0)
            : 1.0;

        _renderedBgLeft = ColorLerp(_renderedBgLeft, targetLeft, cLerp);
        _renderedBgRight = ColorLerp(_renderedBgRight, targetRight, cLerp);
        _renderedBar1 = ColorLerp(_renderedBar1, (_muteState == 2 || _muteState == 3) ? muted : unmuted, cLerp);
        _renderedBar2 = ColorLerp(_renderedBar2, (_muteState == 1 || _muteState == 3) ? muted : unmuted, cLerp);
    }

    private void SyncCycleItemsFromSettings(AppSettings cfg, out int matchedIndex)
    {
        var list = new List<CycleDisplayItem>();
        matchedIndex = 0;

        string normS1 = AppSettings.NormalizeExeName(cfg.Source1);
        string normS2 = AppSettings.NormalizeExeName(cfg.Source2);

        var validPairs = cfg.CrossfadeCycleList
            .Where(p => !string.IsNullOrWhiteSpace(p.Source1) && (p.IsSingleMode || !string.IsNullOrWhiteSpace(p.Source2)))
            .ToList();

        for (int i = 0; i < validPairs.Count; i++)
        {
            var p = validPairs[i];
            list.Add(new CycleDisplayItem(
                AudioCrossfaderWorker.GetResolvedLabel(p.Source1), p.Source1, p.Color1Hex,
                p.IsSingleMode ? "" : AudioCrossfaderWorker.GetResolvedLabel(p.Source2),
                p.IsSingleMode ? "" : p.Source2, p.Color2Hex, p.IsSingleMode));

            if (AppSettings.NormalizeExeName(p.Source1).Equals(normS1, StringComparison.OrdinalIgnoreCase) &&
                AppSettings.NormalizeExeName(p.Source2).Equals(normS2, StringComparison.OrdinalIgnoreCase))
            {
                matchedIndex = i;
            }
        }
        _cycleItems = list;
    }

    internal int GetCarouselItemIndexForSlot(int slotOffset)
    {
        int count = _cycleItems.Count;
        if (count <= 0) return 0;
        int orderSign = string.Equals(_settings.CardOrderDirection, "Descending", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
        return ((_cycleActiveIndex + slotOffset * orderSign) % count + count) % count;
    }

    internal Rect GetCarouselContainerRect(double baseW, double baseH, double scale)
    {
        double pillH = Math.Clamp(baseH * 0.50, 28, 64);
        double maxOrbitDist = (baseH / 2.0) + (pillH / 2.0) + (6.0 * scale);
        double fullWingExtent = (maxOrbitDist - baseH / 2.0) + (pillH * 0.94);

        bool alwaysPreviews = string.Equals(_settings.NeighborPreviewVisibility, "Always", StringComparison.OrdinalIgnoreCase);
        double minWingExtent = alwaysPreviews ? (Math.Clamp(26.0 * scale, 20, 40) * 0.62 + 4.0) : 0.0;
        double wingExtent = minWingExtent + (fullWingExtent - minWingExtent) * _wheelExpansion;

        double containerW = baseW + 18.0;
        double containerX = (ActualWidth - containerW) / 2.0;
        return new Rect(containerX, _stationaryCardOffsetY - wingExtent, containerW, baseH + wingExtent * 2.0);
    }

    internal (Rect leftBox, Rect rightBox) GetMinimalSidePreviewBoxRects(Rect heroRect, double scale, double bump = 0)
    {
        double boxW = Math.Clamp(36.0 * scale, 28, 52);
        double boxH = Math.Clamp(heroRect.Height * 0.68, 34, heroRect.Height - 8);
        double boxY = heroRect.Y + (heroRect.Height - boxH) / 2.0;
        return (
            new Rect(heroRect.Left - (boxW * 0.5) - bump, boxY, boxW, boxH),
            new Rect(heroRect.Right - (boxW * 0.5) + bump, boxY, boxW, boxH));
    }

    internal (Rect topBox, Rect bottomBox) GetCompactTopBottomPreviewBoxRects(Rect heroRect, double scale, double bump = 0)
    {
        double boxW = heroRect.Width * 0.84;
        double boxH = Math.Clamp(26.0 * scale, 20, 40);
        double boxX = heroRect.X + (heroRect.Width - boxW) / 2.0;
        double exposedH = boxH * 0.56;
        return (
            new Rect(boxX, heroRect.Top - exposedH - bump, boxW, boxH),
            new Rect(boxX, heroRect.Bottom - (boxH - exposedH) + bump, boxW, boxH));
    }

    internal static Rect LerpRect(Rect a, Rect b, double t) => new Rect(
        a.X + (b.X - a.X) * t,
        a.Y + (b.Y - a.Y) * t,
        Math.Max(0, a.Width + (b.Width - a.Width) * t),
        Math.Max(0, a.Height + (b.Height - a.Height) * t));

    internal Rect ApplyAlwaysPreviewBlendIfActive(Rect fullCarouselRect, float signedVisualOffset, Rect heroCardRect, double scale)
    {
        bool alwaysPreviews = string.Equals(_settings.NeighborPreviewVisibility, "Always", StringComparison.OrdinalIgnoreCase);
        float dist = Math.Abs(signedVisualOffset);
        if (!alwaysPreviews || dist < 0.05f) return fullCarouselRect;

        var (topBox, bottomBox) = GetCompactTopBottomPreviewBoxRects(heroCardRect, scale);
        Rect previewRect = signedVisualOffset < 0 ? topBox : bottomBox;

        if (dist > 1.35f)
        {
            double extraTuck = (dist - 1.0) * 3.0 * scale;
            previewRect = new Rect(
                previewRect.X + 6.0 * scale,
                previewRect.Y + (signedVisualOffset < 0 ? extraTuck : -extraTuck),
                Math.Max(1, previewRect.Width - 12.0 * scale),
                previewRect.Height);
        }

        return LerpRect(previewRect, fullCarouselRect, Math.Clamp(_wheelExpansion, 0f, 1f));
    }

    internal static WpfBrush CreateCardGradientBrush(WpfColor leftColor, WpfColor rightColor)
    {
        if (leftColor == rightColor) return new SolidColorBrush(leftColor);
        var grad = new LinearGradientBrush { StartPoint = new WpfPoint(0, 0.5), EndPoint = new WpfPoint(1, 0.5) };
        grad.GradientStops.Add(new GradientStop(leftColor, 0.0));
        grad.GradientStops.Add(new GradientStop(leftColor, 0.22));
        grad.GradientStops.Add(new GradientStop(rightColor, 0.78));
        grad.GradientStops.Add(new GradientStop(rightColor, 1.0));
        return grad;
    }

    internal void FillRoundedCardGradient(DrawingContext dc, Geometry geo, Rect bounds, WpfColor leftColor, WpfColor rightColor)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        dc.DrawGeometry(CreateCardGradientBrush(leftColor, rightColor), null, geo);
    }

    internal void DrawStandardHeroCard(DrawingContext dc, Rect heroRect, double scale)
    {
        double radius = GetWin11CornerRadius(scale);
        if (!_suppressCarousel && _neighborPreviewVisibility > 0.01f && _cycleItems.Count > 1)
        {
            for (int s = 2; s >= 1; s--)
            {
                Rect shadowRect = heroRect;
                shadowRect.Inflate(s * 1.8, s * 1.8);
                dc.DrawRoundedRectangle(
                    new SolidColorBrush(WpfColor.FromArgb((byte)((75 * _neighborPreviewVisibility) / s), 0, 0, 0)),
                    null, shadowRect, radius + s, radius + s);
            }
        }

        var heroGeo = new RectangleGeometry(heroRect, radius, radius);
        FillRoundedCardGradient(dc, heroGeo, heroRect, _renderedBgLeft, _renderedBgRight);
        DrawActiveHUDContent(dc, heroRect, _app1Label, _app2Label, _rawSource1, _rawSource2, _app1Vol, _app2Vol, scale, 1.0);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(220, 255, 255, 255)), 1.5), heroGeo);
    }

    private static Geometry CreateHalfRoundedBarGeometry(Rect rect, double radius, bool roundLeft, bool roundRight)
    {
        double r = Math.Min(radius, Math.Min(rect.Width / 2.0, rect.Height / 2.0));
        if (r <= 0.5 || (!roundLeft && !roundRight))
        {
            var box = new RectangleGeometry(rect);
            box.Freeze();
            return box;
        }
        if (roundLeft && roundRight)
        {
            var full = new RectangleGeometry(rect, r, r);
            full.Freeze();
            return full;
        }

        double l = rect.Left, t = rect.Top, ri = rect.Right, b = rect.Bottom;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            if (roundLeft)
            {
                ctx.BeginFigure(new WpfPoint(l + r, t), true, true);
                ctx.LineTo(new WpfPoint(ri, t), true, false);
                ctx.LineTo(new WpfPoint(ri, b), true, false);
                ctx.LineTo(new WpfPoint(l + r, b), true, false);
                ctx.ArcTo(new WpfPoint(l, b - r), new WpfSize(r, r), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new WpfPoint(l, t + r), true, false);
                ctx.ArcTo(new WpfPoint(l + r, t), new WpfSize(r, r), 0, false, SweepDirection.Clockwise, true, false);
            }
            else
            {
                ctx.BeginFigure(new WpfPoint(l, t), true, true);
                ctx.LineTo(new WpfPoint(ri - r, t), true, false);
                ctx.ArcTo(new WpfPoint(ri, t + r), new WpfSize(r, r), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new WpfPoint(ri, b - r), true, false);
                ctx.ArcTo(new WpfPoint(ri - r, b), new WpfSize(r, r), 0, false, SweepDirection.Clockwise, true, false);
                ctx.LineTo(new WpfPoint(l, b), true, false);
            }
        }
        geo.Freeze();
        return geo;
    }

    internal void RenderWideDeckOrder(DrawingContext dc, Rect heroRect, double baseH, double scale, WideCardDrawer drawer, bool drawHeroDropShadow = false)
    {
        int[] deckOrder = { -3, 3, -2, 2, -1, 1, 0 };
        foreach (int offset in deckOrder)
        {
            if (drawHeroDropShadow && offset == 0 && _wheelExpansion > 0.02f)
            {
                float heroSlideOffset = Math.Clamp(1.0f - Math.Abs(_wheelScrollOffset), 0f, 1f);
                byte shadowAlpha = (byte)Math.Clamp(115 * _wheelExpansion * heroSlideOffset, 0, 125);
                if (shadowAlpha > 5)
                {
                    for (int s = 3; s >= 1; s--)
                    {
                        Rect shadowRect = heroRect;
                        shadowRect.Inflate(s * 1.5, s * 2.2);
                        dc.DrawRoundedRectangle(new SolidColorBrush(WpfColor.FromArgb((byte)(shadowAlpha / s), 0, 0, 0)), null, shadowRect, 11 * scale, 11 * scale);
                    }
                }
            }

            int itemIdx = GetCarouselItemIndexForSlot(offset);
            drawer(dc, _cycleItems[itemIdx], offset == 0, offset - _wheelScrollOffset, heroRect, baseH, scale);
        }
    }

    private FormattedText CreateText(string text, double fontSize, WpfColor color, double maxWidth = 0, TextAlignment align = TextAlignment.Left)
    {
        var ft = new FormattedText(
            text ?? "",
            CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            fontSize,
            new SolidColorBrush(color),
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = align
        };
        if (maxWidth > 0) ft.MaxTextWidth = maxWidth;
        return ft;
    }

    private void DrawReadableText(DrawingContext dc, string text, double fontSize, WpfColor color, Rect rect, TextAlignment align)
    {
        if (string.IsNullOrEmpty(text) || color.A <= 4 || rect.Width <= 2) return;
        byte shadowA = (byte)Math.Clamp(color.A * 0.65, 0, 180);
        var shadowFt = CreateText(text, fontSize, WpfColor.FromArgb(shadowA, 0, 0, 0), rect.Width, align);
        var fgFt = CreateText(text, fontSize, color, rect.Width, align);
        double y = rect.Y + (rect.Height - fgFt.Height) / 2.0;
        dc.DrawText(shadowFt, new WpfPoint(rect.X + 1.0, y + 1.2));
        dc.DrawText(fgFt, new WpfPoint(rect.X, y));
    }

    private void DrawSourceIcon(DrawingContext dc, string rawSource, Rect dest, double opacity)
    {
        if (opacity <= 0.01) return;
        var src = AppIconCache.GetWpfIconForSource(rawSource, _settings);
        if (src == null) return;
        if (opacity < 0.99) dc.PushOpacity(opacity);
        dc.DrawImage(src, dest);
        if (opacity < 0.99) dc.Pop();
    }

    internal void DrawActiveHUDContent(
        DrawingContext dc, Rect activeBounds, string label1, string label2,
        string rawSource1, string rawSource2, float vol1, float vol2,
        double scale, double activeHudEmphasis, byte cardAlpha = 255)
    {
        double width = activeBounds.Width;
        double height = activeBounds.Height;
        double topY = activeBounds.Y;
        double centerX = activeBounds.X + width / 2.0;

        bool showName = _settings.OverlayIdentityMode is "Name" or "Both";
        bool showIcon = _settings.OverlayIdentityMode is "Icon" or "Both";
        bool showBar = (_settings.OverlayLevelMode is "Bar" or "Both") && activeHudEmphasis > 0.02;
        bool showPct = (_settings.OverlayLevelMode is "Percentage" or "Both") && activeHudEmphasis > 0.45;

        WpfColor mutedColor = ParseOverlayColor(_settings.MutedColor, WpfColor.FromRgb(255, 71, 87));
        WpfColor unmutedColor = ParseOverlayColor(_settings.UnmutedColor, WpfColor.FromRgb(0, 168, 255));

        if (string.IsNullOrEmpty(rawSource2))
        {
            bool singleMuted = (_muteState != 0) && activeHudEmphasis > 0.5;
            WpfColor textCol = WithAlpha(singleMuted ? mutedColor : Colors.White, cardAlpha);
            double margin = 16.0 + 6.0 * activeHudEmphasis;
            double hRatio = Math.Clamp(activeHudEmphasis, 0.0, 1.0);
            double headerH = height * (0.48 * hRatio + 0.88 * (1.0 - hRatio));
            double headerTop = topY + (6.0 * scale * hRatio) + ((height - headerH) / 2.0 * (1.0 - hRatio));
            double cScale = scale * (0.80 + 0.20 * hRatio);
            double fontSize = Math.Clamp(14.5 * cScale, 8.5, 34.0);

            string namePart = showName ? label1 : "";
            string pctText = singleMuted ? "0%" : $"{(int)Math.Round(vol1 * 100)}%";
            double iconPx = showIcon ? Math.Clamp(20.0 * cScale, 12, 36) : 0;
            double nameW = !string.IsNullOrEmpty(namePart) ? CreateText(namePart, fontSize, textCol).Width + 4 : 0;
            double pctW = (showPct && showBar) ? Math.Max(CreateText(pctText, fontSize, textCol).Width + 4, 36 * cScale) : 0;
            double gap = 6.0 * cScale;
            double totalW = iconPx + (iconPx > 0 && (nameW > 0 || pctW > 0) ? gap : 0) + nameW + (nameW > 0 && pctW > 0 ? gap : 0) + pctW;

            double curX = activeBounds.X + (width - totalW) / 2.0;
            if (iconPx > 0)
            {
                DrawSourceIcon(dc, rawSource1, new Rect(curX, headerTop + (headerH - iconPx) / 2.0, iconPx, iconPx), cardAlpha / 255.0);
                curX += iconPx + gap;
            }
            if (nameW > 0)
            {
                DrawReadableText(dc, namePart, fontSize, textCol, new Rect(curX, headerTop, nameW, headerH), TextAlignment.Left);
                curX += nameW + gap;
            }
            if (pctW > 0)
                DrawReadableText(dc, pctText, fontSize, textCol, new Rect(curX, headerTop, pctW, headerH), TextAlignment.Left);

            if (showBar)
            {
                double barFade = Math.Clamp((activeHudEmphasis - 0.15) / 0.85, 0.0, 1.0);
                if (barFade > 0.01)
                {
                    byte barA = (byte)Math.Clamp(barFade * cardAlpha, 0, 255);
                    byte trackA = (byte)Math.Clamp(barFade * (cardAlpha / 255.0) * 135, 0, 135);
                    double barW = Math.Max(40, width - margin * 2);
                    double barH = Math.Clamp(14 * scale * (0.75 + 0.25 * activeHudEmphasis), 6, 40);
                    double barY = topY + Math.Clamp(height * 0.60, 8, Math.Max(8, height - barH - 5));
                    double r = Math.Min(4, barH / 2.0);
                    dc.DrawRoundedRectangle(new SolidColorBrush(WpfColor.FromArgb(trackA, 12, 12, 15)), null, new Rect(activeBounds.X + margin, barY, barW, barH), r, r);
                    double fillW = vol1 <= 0.01f ? 0 : (vol1 >= 0.985f ? barW : barW * vol1);
                    if (fillW > 0)
                        dc.DrawRoundedRectangle(new SolidColorBrush(WithAlpha(singleMuted ? mutedColor : unmutedColor, barA)), null, new Rect(activeBounds.X + margin, barY, fillW, barH), r, r);
                }
            }
            else if (showPct)
            {
                byte pctA = (byte)Math.Clamp(activeHudEmphasis * cardAlpha, 0, 255);
                string p1 = singleMuted ? "MUTED" : $"{(int)Math.Round(vol1 * 100)}%";
                DrawReadableText(dc, p1, Math.Clamp(20 * cScale, 11, 46), WithAlpha(singleMuted ? mutedColor : unmutedColor, pctA),
                    new Rect(activeBounds.X + margin, topY + height * 0.44, width - margin * 2, height * 0.50), TextAlignment.Center);
            }
            return;
        }

        // Two-source HUD
        byte divA = (byte)Math.Clamp(cardAlpha * 0.55, 0, 140);
        dc.DrawRectangle(new SolidColorBrush(WpfColor.FromArgb(divA, 235, 235, 240)), null,
            new Rect(centerX - 1, topY + height * 0.16, 2, Math.Max(8, height * 0.68)));

        bool app1Muted = (_muteState == 2 || _muteState == 3) && activeHudEmphasis > 0.5;
        bool app2Muted = (_muteState == 1 || _muteState == 3) && activeHudEmphasis > 0.5;
        WpfColor text1Col = WithAlpha(app1Muted ? mutedColor : Colors.White, cardAlpha);
        WpfColor text2Col = WithAlpha(app2Muted ? mutedColor : Colors.White, cardAlpha);

        double sideMargin = 12.0 + 6.0 * activeHudEmphasis;
        double hOffset = Math.Clamp(activeHudEmphasis, 0.0, 1.0);
        double hdrH = height * (0.48 * hOffset + 0.88 * (1.0 - hOffset));
        double hdrTop = topY + (6.0 * scale * hOffset) + ((height - hdrH) / 2.0 * (1.0 - hOffset));
        double contentScale = scale * (0.80 + 0.20 * hOffset);
        double halfW = width / 2.0;

        DrawHeaderBadge(dc, new Rect(activeBounds.X + sideMargin, hdrTop, Math.Max(10, halfW - sideMargin - 10), hdrH),
            label1, rawSource1, vol1, app1Muted, contentScale, showName, showIcon, showPct && showBar, alignRight: true, text1Col);
        DrawHeaderBadge(dc, new Rect(centerX + 10, hdrTop, Math.Max(10, halfW - sideMargin - 10), hdrH),
            label2, rawSource2, vol2, app2Muted, contentScale, showName, showIcon, showPct && showBar, alignRight: false, text2Col);

        if (showBar)
        {
            double barFade = Math.Clamp((activeHudEmphasis - 0.15) / 0.85, 0.0, 1.0);
            if (barFade > 0.01)
            {
                byte barA = (byte)Math.Clamp(barFade * cardAlpha, 0, 255);
                byte trackA = (byte)Math.Clamp(barFade * (cardAlpha / 255.0) * 135, 0, 135);
                double barW = Math.Max(20, halfW - sideMargin - 8);
                double barH = Math.Clamp(14 * scale * (0.75 + 0.25 * activeHudEmphasis), 6, 40);
                double barY = topY + Math.Clamp(height * 0.60, 8, Math.Max(8, height - barH - 5));
                double r = Math.Min(4, barH / 2.0);

                var trackBrush = new SolidColorBrush(WpfColor.FromArgb(trackA, 12, 12, 15));
                dc.DrawGeometry(trackBrush, null, CreateHalfRoundedBarGeometry(new Rect(centerX - barW, barY, barW, barH), r, roundLeft: true, roundRight: false));
                dc.DrawGeometry(trackBrush, null, CreateHalfRoundedBarGeometry(new Rect(centerX, barY, barW, barH), r, roundLeft: false, roundRight: true));

                double fill1 = vol1 <= 0.01f ? 0 : (vol1 >= 0.985f ? barW : barW * vol1);
                if (fill1 > 0)
                    dc.DrawGeometry(new SolidColorBrush(WithAlpha(app1Muted ? mutedColor : unmutedColor, barA)), null,
                        CreateHalfRoundedBarGeometry(new Rect(centerX - fill1, barY, fill1, barH), r, roundLeft: true, roundRight: false));

                double fill2 = vol2 <= 0.01f ? 0 : (vol2 >= 0.985f ? barW : barW * vol2);
                if (fill2 > 0)
                    dc.DrawGeometry(new SolidColorBrush(WithAlpha(app2Muted ? mutedColor : unmutedColor, barA)), null,
                        CreateHalfRoundedBarGeometry(new Rect(centerX, barY, fill2, barH), r, roundLeft: false, roundRight: true));
            }
        }
        else if (showPct)
        {
            byte pctA = (byte)Math.Clamp(activeHudEmphasis * cardAlpha, 0, 255);
            double bigFont = Math.Clamp(20 * contentScale, 11, 46);
            DrawReadableText(dc, app1Muted ? "MUTED" : $"{(int)Math.Round(vol1 * 100)}%", bigFont, WithAlpha(app1Muted ? mutedColor : unmutedColor, pctA),
                new Rect(activeBounds.X + sideMargin, topY + height * 0.44, Math.Max(10, halfW - sideMargin - 6), height * 0.50), TextAlignment.Center);
            DrawReadableText(dc, app2Muted ? "MUTED" : $"{(int)Math.Round(vol2 * 100)}%", bigFont, WithAlpha(app2Muted ? mutedColor : unmutedColor, pctA),
                new Rect(centerX + 6, topY + height * 0.44, Math.Max(10, halfW - sideMargin - 6), height * 0.50), TextAlignment.Center);
        }
    }

    private void DrawHeaderBadge(
        DrawingContext dc, Rect bounds, string label, string rawSource, float vol, bool isMuted,
        double scale, bool showName, bool showIcon, bool showInlinePercent, bool alignRight, WpfColor color)
    {
        double iconPx = showIcon ? Math.Clamp(20.0 * scale, 12, 36) : 0;
        double fontSize = Math.Clamp(14.5 * scale, 8.5, 34.0);
        string namePart = showName ? label : "";
        string pctText = isMuted ? "0%" : $"{(int)Math.Round(vol * 100)}%";
        double gap = 6.0 * scale;
        double cy = bounds.Y + bounds.Height / 2.0;

        if (alignRight)
        {
            double curRight = bounds.Right;
            if (iconPx > 0)
            {
                DrawSourceIcon(dc, rawSource, new Rect(curRight - iconPx, cy - iconPx / 2.0, iconPx, iconPx), color.A / 255.0);
                curRight -= (iconPx + gap);
            }
            if (!string.IsNullOrEmpty(namePart) && curRight > bounds.X + 8)
            {
                double w = Math.Min(CreateText(namePart, fontSize, color).Width + 4, curRight - bounds.X);
                DrawReadableText(dc, namePart, fontSize, color, new Rect(curRight - w, bounds.Y, w, bounds.Height), TextAlignment.Right);
                curRight -= (w + gap);
            }
            if (showInlinePercent && curRight > bounds.X + 8)
                DrawReadableText(dc, pctText, fontSize, color, new Rect(bounds.X, bounds.Y, curRight - bounds.X, bounds.Height), TextAlignment.Right);
        }
        else
        {
            double curLeft = bounds.X;
            if (iconPx > 0)
            {
                DrawSourceIcon(dc, rawSource, new Rect(curLeft, cy - iconPx / 2.0, iconPx, iconPx), color.A / 255.0);
                curLeft += (iconPx + gap);
            }
            if (!string.IsNullOrEmpty(namePart) && bounds.Right > curLeft + 8)
            {
                double w = Math.Min(CreateText(namePart, fontSize, color).Width + 4, bounds.Right - curLeft);
                DrawReadableText(dc, namePart, fontSize, color, new Rect(curLeft, bounds.Y, w, bounds.Height), TextAlignment.Left);
                curLeft += (w + gap);
            }
            if (showInlinePercent && bounds.Right > curLeft + 8)
                DrawReadableText(dc, pctText, fontSize, color, new Rect(curLeft, bounds.Y, bounds.Right - curLeft, bounds.Height), TextAlignment.Left);
        }
    }

    internal void DrawCompactTopBottomPreviewBoxes(DrawingContext dc, Rect heroRect, double scale, double visibility)
    {
        if (_cycleItems.Count < 2 || visibility <= 0.01) return;
        double bump = Math.Sin((1.0 - _compactTransitionProgress) * Math.PI) * 2.5 * scale * (_compactTransitionProgress > 0f ? 1.0 : 0.0);
        var (topBox, bottomBox) = GetCompactTopBottomPreviewBoxRects(heroRect, scale, bump);
        byte alpha = (byte)Math.Clamp(235 * visibility, 0, 235);
        DrawSingleTopBottomPreviewBar(dc, topBox, _cycleItems[GetCarouselItemIndexForSlot(-1)], scale, true, alpha);
        DrawSingleTopBottomPreviewBar(dc, bottomBox, _cycleItems[GetCarouselItemIndexForSlot(1)], scale, false, alpha);
    }

    internal void DrawSingleTopBottomPreviewBar(DrawingContext dc, Rect barRect, CycleDisplayItem item, double scale, bool isTopSide, byte alpha = 235)
    {
        if (barRect.Width <= 8 || barRect.Height <= 4 || alpha <= 8) return;
        double r = Math.Clamp(7 * scale, 5, 12);
        WpfColor surface = WpfColor.FromRgb(26, 27, 32);
        WpfColor col1 = _settings.UseSourceBackgroundColors ? ColorLerp(surface, ParseOverlayColor(item.Color1Hex, WpfColor.FromRgb(40, 80, 120)), 0.68) : surface;
        WpfColor col2 = item.IsSingleSource ? col1 : (_settings.UseSourceBackgroundColors ? ColorLerp(surface, ParseOverlayColor(item.Color2Hex, WpfColor.FromRgb(95, 45, 85)), 0.68) : surface);

        var geo = new RectangleGeometry(barRect, r, r);
        FillRoundedCardGradient(dc, geo, barRect, WithAlpha(col1, alpha), WithAlpha(col2, alpha));

        double exposedH = barRect.Height * 0.56;
        Rect lip = isTopSide ? new Rect(barRect.X, barRect.Y + 1, barRect.Width, exposedH) : new Rect(barRect.X, barRect.Bottom - exposedH - 1, barRect.Width, exposedH);
        byte textA = (byte)Math.Clamp(alpha * 0.96, 0, 245);
        bool showName = _settings.OverlayIdentityMode is "Name" or "Both";
        bool showIcon = _settings.OverlayIdentityMode is "Icon" or "Both";

        if (item.IsSingleSource)
            DrawCenteredPillIdentity(dc, new Rect(lip.X + 12 * scale, lip.Y, Math.Max(4, lip.Width - 24 * scale), lip.Height), item.Label1, item.RawSource1, textA, scale * 0.72, showName, showIcon);
        else
        {
            double cx = lip.X + lip.Width / 2.0;
            DrawPillSideIdentity(dc, new Rect(lip.X + 10 * scale, lip.Y, Math.Max(4, lip.Width / 2.0 - 18 * scale), lip.Height), item.Label1, item.RawSource1, textA, scale * 0.72, showName, showIcon, false);
            DrawPillSideIdentity(dc, new Rect(cx + 8 * scale, lip.Y, Math.Max(4, lip.Width / 2.0 - 18 * scale), lip.Height), item.Label2, item.RawSource2, textA, scale * 0.72, showName, showIcon, true);
        }

        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb((byte)(alpha * 0.60), 255, 255, 255)), 1.1), geo);
    }

    internal void DrawMinimalSidePreviewBoxes(DrawingContext dc, Rect heroRect, double scale, double visibility)
    {
        if (_cycleItems.Count < 2 || visibility <= 0.01) return;
        double bump = Math.Sin((1.0 - _compactTransitionProgress) * Math.PI) * 2.5 * scale * (_compactTransitionProgress > 0f ? 1.0 : 0.0);
        var (leftBox, rightBox) = GetMinimalSidePreviewBoxRects(heroRect, scale, bump);
        byte alpha = (byte)Math.Clamp(230 * visibility, 0, 230);
        DrawSingleNeighborPreviewBox(dc, leftBox, _cycleItems[GetCarouselItemIndexForSlot(-1)], scale, true, alpha);
        DrawSingleNeighborPreviewBox(dc, rightBox, _cycleItems[GetCarouselItemIndexForSlot(1)], scale, false, alpha);
    }

    internal void DrawSingleNeighborPreviewBox(DrawingContext dc, Rect boxRect, CycleDisplayItem item, double scale, bool? isLeftSide = null, byte alpha = 230)
    {
        if (boxRect.Width <= 4 || boxRect.Height <= 4 || alpha <= 8) return;
        double r = Math.Clamp(6 * scale, 4, 10);
        WpfColor surface = WpfColor.FromRgb(26, 27, 32);
        WpfColor col1 = _settings.UseSourceBackgroundColors ? ColorLerp(surface, ParseOverlayColor(item.Color1Hex, WpfColor.FromRgb(40, 80, 120)), 0.75) : surface;
        WpfColor col2 = item.IsSingleSource ? col1 : (_settings.UseSourceBackgroundColors ? ColorLerp(surface, ParseOverlayColor(item.Color2Hex, WpfColor.FromRgb(95, 45, 85)), 0.75) : surface);

        var geo = new RectangleGeometry(boxRect, r, r);
        dc.PushClip(geo);

        Rect visibleZone = isLeftSide == true
            ? new Rect(boxRect.X, boxRect.Y, boxRect.Width * 0.54, boxRect.Height)
            : (isLeftSide == false ? new Rect(boxRect.X + boxRect.Width * 0.46, boxRect.Y, boxRect.Width * 0.54, boxRect.Height) : boxRect);

        if (item.IsSingleSource)
        {
            dc.DrawRectangle(new SolidColorBrush(WithAlpha(col1, alpha)), null, boxRect);
        }
        else
        {
            double halfH = boxRect.Height / 2.0;
            dc.DrawRectangle(new SolidColorBrush(WithAlpha(col1, alpha)), null, new Rect(boxRect.X, boxRect.Y, boxRect.Width, halfH + 0.5));
            dc.DrawRectangle(new SolidColorBrush(WithAlpha(col2, alpha)), null, new Rect(boxRect.X, boxRect.Y + halfH, boxRect.Width, halfH));
        }

        if (_settings.OverlayIdentityMode is "Icon" or "Both")
        {
            double op = (alpha / 255.0) * 0.92;
            if (item.IsSingleSource)
            {
                double sz = Math.Clamp(13 * scale, 10, Math.Max(10, Math.Min(visibleZone.Width - 3, visibleZone.Height - 4)));
                DrawSourceIcon(dc, item.RawSource1, new Rect(visibleZone.X + (visibleZone.Width - sz) / 2.0, visibleZone.Y + (visibleZone.Height - sz) / 2.0, sz, sz), op);
            }
            else
            {
                double sz = Math.Clamp(11 * scale, 9, Math.Max(9, Math.Min(visibleZone.Width - 3, visibleZone.Height / 2.0 - 3)));
                double cx = visibleZone.X + (visibleZone.Width - sz) / 2.0;
                DrawSourceIcon(dc, item.RawSource1, new Rect(cx, visibleZone.Y + visibleZone.Height * 0.25 - sz / 2.0, sz, sz), op);
                DrawSourceIcon(dc, item.RawSource2, new Rect(cx, visibleZone.Y + visibleZone.Height * 0.75 - sz / 2.0, sz, sz), op);
            }
        }

        dc.Pop();
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb((byte)(alpha * 0.65), 255, 255, 255)), 1.1), geo);
    }

    internal void DrawPillSideIdentity(DrawingContext dc, Rect zone, string label, string rawSource, byte alpha, double scale, bool showName, bool showIcon, bool isRightSide)
    {
        if (zone.Width <= 10 || alpha <= 5) return;
        double iconPx = showIcon ? Math.Clamp(16 * scale, 12, 24) : 0;
        double gap = 6 * scale;
        double fontSize = Math.Clamp(12 * scale, 8.5, 22);
        WpfColor col = WpfColor.FromArgb(alpha, 238, 240, 245);
        double cy = zone.Y + zone.Height / 2.0;

        if (!isRightSide)
        {
            double curRight = zone.Right;
            if (iconPx > 0)
            {
                DrawSourceIcon(dc, rawSource, new Rect(curRight - iconPx, cy - iconPx / 2.0, iconPx, iconPx), alpha / 255.0);
                curRight -= (iconPx + gap);
            }
            if (showName && !string.IsNullOrEmpty(label) && curRight > zone.Left + 8)
                DrawReadableText(dc, label, fontSize, col, new Rect(zone.Left, zone.Y, curRight - zone.Left, zone.Height), TextAlignment.Right);
        }
        else
        {
            double curLeft = zone.Left;
            if (iconPx > 0)
            {
                DrawSourceIcon(dc, rawSource, new Rect(curLeft, cy - iconPx / 2.0, iconPx, iconPx), alpha / 255.0);
                curLeft += (iconPx + gap);
            }
            if (showName && !string.IsNullOrEmpty(label) && zone.Right > curLeft + 8)
                DrawReadableText(dc, label, fontSize, col, new Rect(curLeft, zone.Y, zone.Right - curLeft, zone.Height), TextAlignment.Left);
        }
    }

    internal void DrawCenteredPillIdentity(DrawingContext dc, Rect zone, string label, string rawSource, byte alpha, double scale, bool showName, bool showIcon)
    {
        if (zone.Width <= 10 || alpha <= 5) return;
        double iconPx = showIcon ? Math.Clamp(16 * scale, 12, 24) : 0;
        double gap = 6 * scale;
        double fontSize = Math.Clamp(12 * scale, 8.5, 22);
        WpfColor col = WpfColor.FromArgb(alpha, 238, 240, 245);

        double textW = (showName && !string.IsNullOrEmpty(label)) ? Math.Min(CreateText(label, fontSize, col).Width + 4, Math.Max(0, zone.Width - iconPx - gap)) : 0;
        double totalW = iconPx + (iconPx > 0 && textW > 0 ? gap : 0) + textW;
        double startX = zone.X + (zone.Width - totalW) / 2.0;
        double cy = zone.Y + zone.Height / 2.0;

        if (iconPx > 0)
        {
            DrawSourceIcon(dc, rawSource, new Rect(startX, cy - iconPx / 2.0, iconPx, iconPx), alpha / 255.0);
            startX += iconPx + gap;
        }
        if (textW > 4)
            DrawReadableText(dc, label, fontSize, col, new Rect(startX, zone.Y, textW, zone.Height), TextAlignment.Left);
    }

    internal static Geometry CreateRoundedTrapezoidGeometry(WpfPoint[] pts, double radius)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            if (pts == null || pts.Length != 4) return geo;
            ctx.BeginFigure(pts[0], isFilled: true, isClosed: true);
            ctx.LineTo(pts[1], true, false);
            ctx.LineTo(pts[2], true, false);
            ctx.LineTo(pts[3], true, false);
        }
        geo.Freeze();
        return geo;
    }
}