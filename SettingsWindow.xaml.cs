using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfMessageBox = System.Windows.MessageBox;
using WpfCursors = System.Windows.Input.Cursors;
using WpfImage = System.Windows.Controls.Image;
using WpfPath = System.Windows.Shapes.Path;
using WpfBrush = System.Windows.Media.Brush;
using WpfPanel = System.Windows.Controls.Panel;

namespace AudioCrossfader.Wpf;

public partial class SettingsWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

    private const int ENUM_CURRENT_SETTINGS = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
    }

    private static readonly string[] GlobalMuteModeOptions =
    {
        "Cycle R → L", "Cycle L → R", "Mute Both", "Mute Left", "Mute Right"
    };

    private static readonly string[] ScreenPositions =
    {
        "Bottom Center", "Top Center", "Bottom Right", "Bottom Left", "Top Right", "Top Left"
    };

    private readonly TrayApplicationContext _context;
    private AppSettings _draftSettings;
    private AppSettings _savedSettingsSnapshot;
    private DetectedAudioPrograms _detectedAudio;
    private bool _isInitializing = true;
    private bool _isAnimating = false;
    private int _activeTabIndex = 0;

    private bool _isRecording = false;
    private WpfButton? _activeKeybindButton = null;
    private Action<int>? _activeKeyCommitCallback = null;

    public SettingsWindow(AppSettings initialSettings, TrayApplicationContext context)
    {
        InitializeComponent();

        _context = context;
        _draftSettings = initialSettings.Clone();
        _savedSettingsSnapshot = initialSettings.Clone();
        _detectedAudio = AudioProcessDetector.Scan();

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

        CmbIdentityMode.ItemsSource = new[] { "Both", "Name", "Icon" };
        CmbLevelMode.ItemsSource = new[] { "Both", "Bar", "Percentage" };
        CmbPosition.ItemsSource = ScreenPositions;
        CmbIdentityMode.ItemsSource = new[] { "Both", "Name", "Icon" };
        CmbLevelMode.ItemsSource = new[] { "Both", "Bar", "Percentage" };
        CmbPosition.ItemsSource = ScreenPositions;
        CmbMaxFps.ItemsSource = new[] { "Unlimited (Native)", "30 FPS", "60 FPS", "120 FPS", "144 FPS" };

        AttachEditableSliderTextBox(SldOverlayOpacity, TxtOpacityVal, "%");
        AttachEditableSliderTextBox(SldStepSize, TxtStepSizeVal, "%");
        AttachEditableSliderTextBox(SldInterpSpeed, TxtInterpSpeedVal, "");

        AttachClickAndDragSlider(SldOverlayOpacity);
        AttachClickAndDragSlider(SldStepSize);
        AttachClickAndDragSlider(SldInterpSpeed);

        LoadSettingsIntoUI(_draftSettings);
        MarkClean();
    }

    public void SyncActiveSourcesFromCycle(AppSettings mutated)
    {
        _draftSettings.Source1 = mutated.Source1;
        _draftSettings.Source1Color = mutated.Source1Color;
        _draftSettings.Source2 = mutated.Source2;
        _draftSettings.Source2Color = mutated.Source2Color;

        _savedSettingsSnapshot.Source1 = mutated.Source1;
        _savedSettingsSnapshot.Source1Color = mutated.Source1Color;
        _savedSettingsSnapshot.Source2 = mutated.Source2;
        _savedSettingsSnapshot.Source2Color = mutated.Source2Color;
    }

    // ==================== ANIMATION HELPERS ====================

    private static WpfPath CreateVectorIcon(string geometryData, WpfBrush? fill = null, WpfBrush? stroke = null, double strokeThickness = 0)
    {
        return new WpfPath
        {
            Data = Geometry.Parse(geometryData),
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.None
        };
    }

    private static WpfPath CreateUpArrowIcon() => CreateVectorIcon("M 0,6 L 4.5,0 L 9,6 Z", fill: WpfBrushes.White);
    private static WpfPath CreateDownArrowIcon() => CreateVectorIcon("M 0,0 L 9,0 L 4.5,6 Z", fill: WpfBrushes.White);
    private static WpfPath CreateCloseXIcon() => CreateVectorIcon("M 0,0 L 8,8 M 8,0 L 0,8", stroke: WpfBrushes.White, strokeThickness: 1.8);

    private void AnimateSlideIn(FrameworkElement element, double durationMs = 190)
    {
        var scale = new ScaleTransform(1, 0);
        element.LayoutTransform = scale;
        element.Opacity = 0;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease });
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease });
    }

    private void AnimateSlideOutAndRemove(FrameworkElement element, Action onCompleted, double durationMs = 180)
    {
        if (_isAnimating) return;
        _isAnimating = true;

        var scale = new ScaleTransform(1, 1);
        element.LayoutTransform = scale;

        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var animY = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease };
        var animOp = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(durationMs * 0.85)) { EasingFunction = ease };

        animY.Completed += (_, _) =>
        {
            _isAnimating = false;
            onCompleted();
        };

        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animY);
        element.BeginAnimation(OpacityProperty, animOp);
    }

    private void AnimateSwapElements(StackPanel host, int indexA, int indexB, Action onCompleted)
    {
        if (_isAnimating || indexA < 0 || indexB < 0 || indexA >= host.Children.Count || indexB >= host.Children.Count)
            return;

        _isAnimating = true;
        var elA = (FrameworkElement)host.Children[indexA];
        var elB = (FrameworkElement)host.Children[indexB];

        double distA = elB.ActualHeight + elB.Margin.Top + elB.Margin.Bottom;
        double distB = elA.ActualHeight + elA.Margin.Top + elA.Margin.Bottom;
        double dir = indexB > indexA ? 1 : -1;

        var trA = new TranslateTransform();
        var trB = new TranslateTransform();
        elA.RenderTransform = trA;
        elB.RenderTransform = trB;
        WpfPanel.SetZIndex(elA, 10);
        WpfPanel.SetZIndex(elB, 0);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var animA = new DoubleAnimation(0, dir * distA, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease };
        var animB = new DoubleAnimation(0, -dir * distB, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease };

        animA.Completed += (_, _) =>
        {
            elA.RenderTransform = null;
            elB.RenderTransform = null;
            WpfPanel.SetZIndex(elA, 0);
            _isAnimating = false;
            onCompleted();
        };

        trA.BeginAnimation(TranslateTransform.YProperty, animA);
        trB.BeginAnimation(TranslateTransform.YProperty, animB);
    }

    private Border BuildAnimatedShutter(string title, FrameworkElement content)
    {
        bool isExpanded = false;
        var outer = new Border
        {
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(64, 64, 68)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(0, 4, 0, 0)
        };

        var root = new StackPanel();
        var headerBorder = new Border
        {
            Background = WpfBrushes.Transparent,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(4, 5, 6, 5),
            Cursor = WpfCursors.Hand
        };

        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var lbl = new TextBlock
        {
            Text = title,
            Foreground = new SolidColorBrush(WpfColor.FromRgb(96, 205, 255)),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        var chevron = CreateVectorIcon("M 0,0 L 9,0 L 4.5,5.5 Z", fill: new SolidColorBrush(WpfColor.FromRgb(96, 205, 255)));
        var chevronRot = new RotateTransform(0);
        chevron.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        chevron.RenderTransform = chevronRot;

        Grid.SetColumn(lbl, 0);
        Grid.SetColumn(chevron, 1);
        headerGrid.Children.Add(lbl);
        headerGrid.Children.Add(chevron);
        headerBorder.Child = headerGrid;

        var contentClip = new Border { Child = content, Visibility = Visibility.Collapsed };
        var contentScale = new ScaleTransform(1, 0);
        contentClip.LayoutTransform = contentScale;

        headerBorder.MouseEnter += (_, _) => headerBorder.Background = new SolidColorBrush(WpfColor.FromRgb(52, 52, 55));
        headerBorder.MouseLeave += (_, _) => headerBorder.Background = WpfBrushes.Transparent;
        headerBorder.MouseLeftButtonDown += (_, _) =>
        {
            CancelRecording();
            isExpanded = !isExpanded;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            chevronRot.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(isExpanded ? 180 : 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });

            if (isExpanded)
            {
                contentClip.Visibility = Visibility.Visible;
                contentScale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            }
            else
            {
                var collapseAnim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
                collapseAnim.Completed += (_, _) =>
                {
                    if (!isExpanded) contentClip.Visibility = Visibility.Collapsed;
                };
                contentScale.BeginAnimation(ScaleTransform.ScaleYProperty, collapseAnim);
            }
        };

        root.Children.Add(headerBorder);
        root.Children.Add(contentClip);
        outer.Child = root;
        return outer;
    }

    // ==================== NAV PILL ANIMATION ====================

    private void NavTrackGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateNavPillPosition(immediate: true);
    }

    private void NavTab_Checked(object sender, RoutedEventArgs e)
    {
        if (PageSources == null) return;
        CancelRecording();

        _activeTabIndex = NavGroups.IsChecked == true ? 1
            : (NavOverlay.IsChecked == true ? 2
            : (NavBehavior.IsChecked == true ? 3 : 0));

        PageSources.Visibility = _activeTabIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageGroups.Visibility = _activeTabIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageOverlay.Visibility = _activeTabIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageBehavior.Visibility = _activeTabIndex == 3 ? Visibility.Visible : Visibility.Collapsed;

        UpdateNavPillPosition(immediate: _isInitializing);
    }

    private void UpdateNavPillPosition(bool immediate)
    {
        if (NavTrackGrid == null || NavTrackGrid.ActualWidth <= 0) return;
        double tabW = NavTrackGrid.ActualWidth / 4.0;
        NavHighlightPill.Width = tabW;
        double targetX = _activeTabIndex * tabW;

        if (immediate)
        {
            NavPillTransform.BeginAnimation(TranslateTransform.XProperty, null);
            NavPillTransform.X = targetX;
        }
        else
        {
            var anim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            NavPillTransform.BeginAnimation(TranslateTransform.XProperty, anim);
        }
    }

    // ==================== LOAD SETTINGS ====================

    private void LoadSettingsIntoUI(AppSettings settings)
    {
        _isInitializing = true;
        _detectedAudio = AudioProcessDetector.Scan();
        settings.EnsureCollectionsInitialized();
        ChkRememberVolume.IsChecked = settings.RememberVolumeOnStartup;

        RebuildCollectionsUI();
        RebuildGroupsUI();
        RebuildMonitorRowsUI();

        ChkPinOverlay.IsChecked = settings.KeepOverlayOnWhileSettingsOpen;
        CmbIdentityMode.SelectedItem = settings.OverlayIdentityMode ?? "Both";
        CmbLevelMode.SelectedItem = settings.OverlayLevelMode ?? "Both";
        SldOverlayOpacity.Value = Math.Clamp(settings.OverlayOpacity, 10, 100);
        TxtOpacityVal.Text = $"{(int)SldOverlayOpacity.Value}%";
        SwatchUnmuted.Background = new SolidColorBrush(ParseWpfColor(settings.UnmutedColor, WpfColor.FromRgb(0, 168, 255)));
        SwatchMuted.Background = new SolidColorBrush(ParseWpfColor(settings.MutedColor, WpfColor.FromRgb(255, 71, 87)));
        ChkUseSourceBg.IsChecked = settings.UseSourceBackgroundColors;
        ChkFadeBgWithVolume.IsChecked = settings.FadeBgColorWithVolume;
        ChkFadeBgWithVolume.IsEnabled = settings.UseSourceBackgroundColors;

        CmbPosition.SelectedItem = settings.OverlayPosition ?? "Bottom Center";
        ChkFollowMonitor.IsChecked = settings.FollowActiveMonitor;
        MonitorRowsHost.IsEnabled = !settings.FollowActiveMonitor;
        TxtWidth.Text = settings.OverlayWidth.ToString();
        TxtHeight.Text = settings.OverlayHeight.ToString();
        TxtPopupDuration.Text = settings.PopupDurationMs.ToString();
        TxtWidth.Text = settings.OverlayWidth.ToString();
        TxtHeight.Text = settings.OverlayHeight.ToString();
        TxtPopupDuration.Text = settings.PopupDurationMs.ToString();
        CmbMaxFps.SelectedItem = settings.OverlayMaxFps switch
        {
            30 => "30 FPS",
            60 => "60 FPS",
            120 => "120 FPS",
            144 => "144 FPS",
            _ => "Unlimited (Native)"
        };

        SldStepSize.Value = Math.Clamp(settings.StepSize, 1, 50);
        TxtStepSizeVal.Text = $"{(int)SldStepSize.Value}%";
        SldInterpSpeed.Value = Math.Clamp(settings.InterpolationSpeed, 5, 100);
        TxtInterpSpeedVal.Text = $"{(int)SldInterpSpeed.Value}";
        ChkInterpolation.IsChecked = settings.EnableInterpolation;
        SldInterpSpeed.IsEnabled = settings.EnableInterpolation;
        ChkBuffer.IsChecked = settings.EnableEqualizationBuffer;
        ChkStartup.IsChecked = settings.RunOnStartup;

        _isInitializing = false;
    }

    // ==================== SOURCES TAB (CHANNEL COLLECTIONS) ====================

    private void BtnAddCollection_Click(object sender, RoutedEventArgs e)
    {
        if (_isAnimating) return;
        _draftSettings.EnsureCollectionsInitialized();
        var newCol = new ChannelCollection
        {
            Name = $"Collection {_draftSettings.Collections.Count + 1}",
            Channels = new List<AudioChannel>
            {
                new AudioChannel
                {
                    Source1 = "", Color1Hex = "#0E0466",
                    Source2 = "", Color2Hex = "#DA043A",
                    ControlMode = "Volume"
                }
            }
        };
        _draftSettings.Collections.Add(newCol);
        MarkDirty();

        var card = BuildCollectionCard(newCol, GetAvailableSourceOptions());
        CollectionsHost.Children.Add(card);
        AnimateSlideIn(card);
        RefreshCollectionDeleteButtons();
    }

    private void RefreshCollectionDeleteButtons()
    {
        bool canDelete = _draftSettings.Collections.Count > 1;
        foreach (Border card in CollectionsHost.Children.OfType<Border>())
        {
            if (card.Tag is WpfButton delBtn) delBtn.IsEnabled = canDelete;
        }
    }

    private void RebuildCollectionsUI()
    {
        CollectionsHost.Children.Clear();
        var sourceOptions = GetAvailableSourceOptions();

        foreach (var col in _draftSettings.Collections)
        {
            if (col.Channels.Count == 0)
                col.Channels.Add(new AudioChannel { ControlMode = "Volume" });

            CollectionsHost.Children.Add(BuildCollectionCard(col, sourceOptions));
        }
        RefreshCollectionDeleteButtons();
    }

    private Border BuildCollectionCard(ChannelCollection col, List<string> sourceOptions)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(WpfColor.FromRgb(43, 43, 45)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(64, 64, 68)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 10)
        };

        var root = new StackPanel();
        var channelsStack = new StackPanel();

        var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var lblCol = new TextBlock
        {
            Text = "Collection:",
            Foreground = new SolidColorBrush(WpfColor.FromRgb(96, 205, 255)),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetColumn(lblCol, 0);
        headerGrid.Children.Add(lblCol);

        var txtName = new WpfTextBox { Text = col.Name, Height = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0) };
        txtName.TextChanged += (_, _) => { if (!_isInitializing) { col.Name = txtName.Text.Trim(); MarkDirty(); } };
        Grid.SetColumn(txtName, 1);
        headerGrid.Children.Add(txtName);

        var btnAddChannel = new WpfButton
        {
            Content = "+ Add Channel",
            Style = (Style)FindResource("PrimaryButtonStyle"),
            Height = 26,
            Margin = new Thickness(0, 0, 6, 0)
        };
        btnAddChannel.Click += (_, _) =>
        {
            if (_isAnimating) return;
            var newCh = new AudioChannel
            {
                Source1 = "", Color1Hex = "#0E0466",
                Source2 = "", Color2Hex = "#DA043A",
                ControlMode = "Volume"
            };
            col.Channels.Add(newCh);
            MarkDirty();

            var chCard = BuildChannelCard(col, newCh, channelsStack, GetAvailableSourceOptions());
            channelsStack.Children.Add(chCard);
            AnimateSlideIn(chCard);
            RefreshChannelCardButtons(col, channelsStack);
        };
        Grid.SetColumn(btnAddChannel, 2);
        headerGrid.Children.Add(btnAddChannel);

        var btnDeleteCol = new WpfButton
        {
            Content = "Delete",
            Style = (Style)FindResource("DangerButtonStyle"),
            Height = 26,
            IsEnabled = _draftSettings.Collections.Count > 1
        };
        card.Tag = btnDeleteCol;
        btnDeleteCol.Click += (_, _) =>
        {
            if (_isAnimating || _draftSettings.Collections.Count <= 1) return;
            string title = string.IsNullOrWhiteSpace(col.Name) ? "this collection" : $"\"{col.Name}\"";
            var res = WpfMessageBox.Show(
                this,
                $"Are you sure you want to delete {title} and all of its channels?",
                "Delete Collection?",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Yes)
            {
                AnimateSlideOutAndRemove(card, () =>
                {
                    _draftSettings.Collections.Remove(col);
                    CollectionsHost.Children.Remove(card);
                    RefreshCollectionDeleteButtons();
                    MarkDirty();
                    PushLivePreviewIfActive();
                });
            }
        };
        Grid.SetColumn(btnDeleteCol, 3);
        headerGrid.Children.Add(btnDeleteCol);

        root.Children.Add(headerGrid);

        for (int i = 0; i < col.Channels.Count; i++)
        {
            channelsStack.Children.Add(BuildChannelCard(col, col.Channels[i], channelsStack, sourceOptions));
        }
        RefreshChannelCardButtons(col, channelsStack);
        root.Children.Add(channelsStack);

        root.Children.Add(BuildAnimatedShutter("Collection Hotkeys (Click to bind, Esc to clear)", BuildCollectionHotkeysContent(col)));
        root.Children.Add(BuildAnimatedShutter("Carousel Appearance & Behavior", BuildCollectionAppearanceContent(col)));

        card.Child = root;
        return card;
    }

    private void RefreshChannelCardButtons(ChannelCollection col, StackPanel channelsStack)
    {
        for (int i = 0; i < channelsStack.Children.Count; i++)
        {
            if (channelsStack.Children[i] is Border card && card.Tag is ValueTuple<WpfButton, WpfButton, WpfButton> btns)
            {
                btns.Item1.IsEnabled = i > 0;
                btns.Item2.IsEnabled = i < col.Channels.Count - 1;
                btns.Item3.IsEnabled = col.Channels.Count > 1;
            }
        }
    }

    private Border BuildChannelCard(ChannelCollection col, AudioChannel channel, StackPanel channelsStack, List<string> sourceOptions)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(WpfColor.FromRgb(52, 52, 55)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(70, 70, 74)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 6)
        };

        // Exact 3-row layout:
        // Row 0: Mode: [Dropdown] [CheckBox Invert]  [▲]  [Top half of ✕]
        // Row 1: L:/S: [Swatch]   [Editable Dropdown] [Browse] [▼] [Bottom half of ✕]
        // Row 2: R:    [Swatch]   [Editable Dropdown] [Browse]
        var mainStack = new StackPanel();

        var topGrid = new Grid();
        topGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        topGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
        topGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) }); // Up / Down
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) }); // Tall X button

        // --- Row 0 Left: Mode + Invert ---
        var modeRow = new Grid();
        modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        modeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var lblMode = new TextBlock { Text = "Mode:", VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(WpfColor.FromRgb(190, 190, 190)), FontWeight = FontWeights.SemiBold };
        Grid.SetColumn(lblMode, 0);
        modeRow.Children.Add(lblMode);

        var cmbMode = new WpfComboBox { Height = 25, ItemsSource = new[] { "Volume", "Balance", "Crossfade" } };
        cmbMode.SelectedItem = channel.IsSingleMode ? "Volume" : (channel.IsCrossfadeMode ? "Crossfade" : "Balance");
        Grid.SetColumn(cmbMode, 1);
        modeRow.Children.Add(cmbMode);

        var chkInvert = new WpfCheckBox { Content = "Invert", IsChecked = channel.InvertDirection, Margin = new Thickness(8, 0, 6, 0) };
        chkInvert.Checked += (_, _) => { if (!_isInitializing) { channel.InvertDirection = true; MarkDirty(); } };
        chkInvert.Unchecked += (_, _) => { if (!_isInitializing) { channel.InvertDirection = false; MarkDirty(); } };
        Grid.SetColumn(chkInvert, 2);
        modeRow.Children.Add(chkInvert);

        Grid.SetRow(modeRow, 0);
        Grid.SetColumn(modeRow, 0);
        topGrid.Children.Add(modeRow);

        // --- Row 2 Left: L:/S: + Swatch + Editable Combo + Browse ---
        var lblS1 = new TextBlock { Text = channel.IsSingleMode ? "S:" : "L:", VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(WpfColor.FromRgb(190, 190, 190)), FontWeight = FontWeights.SemiBold };
        var row1Source = BuildSourceRow(lblS1, channel.Color1Hex, hex => channel.Color1Hex = hex, channel.Source1, val => channel.Source1 = val, sourceOptions, col, channel);
        row1Source.Margin = new Thickness(0, 0, 4, 0);
        Grid.SetRow(row1Source, 2);
        Grid.SetColumn(row1Source, 0);
        topGrid.Children.Add(row1Source);

        // --- Up Arrow Button (Row 0, Col 1) ---
        var btnUp = new WpfButton { Content = CreateUpArrowIcon(), Width = 30, Height = 25, Style = (Style)FindResource("ModernButtonStyle") };
        btnUp.Click += (_, _) =>
        {
            int curIdx = col.Channels.IndexOf(channel);
            if (_isAnimating || curIdx <= 0) return;
            AnimateSwapElements(channelsStack, curIdx, curIdx - 1, () =>
            {
                (col.Channels[curIdx], col.Channels[curIdx - 1]) = (col.Channels[curIdx - 1], col.Channels[curIdx]);
                channelsStack.Children.RemoveAt(curIdx);
                channelsStack.Children.Insert(curIdx - 1, card);
                RefreshChannelCardButtons(col, channelsStack);
                MarkDirty();
                TriggerCollectionLivePreview(col);
            });
        };
        Grid.SetRow(btnUp, 0);
        Grid.SetColumn(btnUp, 1);
        topGrid.Children.Add(btnUp);

        // --- Down Arrow Button (Row 2, Col 1) ---
        var btnDown = new WpfButton { Content = CreateDownArrowIcon(), Width = 30, Height = 25, Style = (Style)FindResource("ModernButtonStyle") };
        btnDown.Click += (_, _) =>
        {
            int curIdx = col.Channels.IndexOf(channel);
            if (_isAnimating || curIdx < 0 || curIdx >= col.Channels.Count - 1) return;
            AnimateSwapElements(channelsStack, curIdx, curIdx + 1, () =>
            {
                (col.Channels[curIdx], col.Channels[curIdx + 1]) = (col.Channels[curIdx + 1], col.Channels[curIdx]);
                channelsStack.Children.RemoveAt(curIdx);
                channelsStack.Children.Insert(curIdx + 1, card);
                RefreshChannelCardButtons(col, channelsStack);
                MarkDirty();
                TriggerCollectionLivePreview(col);
            });
        };
        Grid.SetRow(btnDown, 2);
        Grid.SetColumn(btnDown, 1);
        topGrid.Children.Add(btnDown);

        // --- Tall Delete X Button (Spans Row 0..2, Col 2) ---
        var btnDel = new WpfButton { Content = CreateCloseXIcon(), Width = 30, VerticalAlignment = VerticalAlignment.Stretch, Style = (Style)FindResource("DangerButtonStyle") };
        btnDel.Click += (_, _) =>
        {
            int curIdx = col.Channels.IndexOf(channel);
            if (_isAnimating || curIdx < 0 || col.Channels.Count <= 1) return;
            AnimateSlideOutAndRemove(card, () =>
            {
                col.Channels.Remove(channel);
                channelsStack.Children.Remove(card);
                RefreshChannelCardButtons(col, channelsStack);
                MarkDirty();
                TriggerCollectionLivePreview(col);
            });
        };
        Grid.SetRow(btnDel, 0);
        Grid.SetRowSpan(btnDel, 3);
        Grid.SetColumn(btnDel, 2);
        topGrid.Children.Add(btnDel);

        mainStack.Children.Add(topGrid);

        // --- Row 3: R: + Swatch + Editable Combo + Browse (aligned with Row 2) ---
        var row2Wrap = new Grid { Margin = new Thickness(0, 6, 66, 0) };
        var lblS2 = new TextBlock { Text = "R:", VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(WpfColor.FromRgb(190, 190, 190)), FontWeight = FontWeights.SemiBold };
        var row2Source = BuildSourceRow(lblS2, channel.Color2Hex, hex => channel.Color2Hex = hex, channel.Source2, val => channel.Source2 = val, sourceOptions, col, channel);
        row2Source.Margin = new Thickness(0, 0, 4, 0);
        row2Wrap.Children.Add(row2Source);

        var row2Scale = new ScaleTransform(1, channel.IsSingleMode ? 0 : 1);
        row2Wrap.LayoutTransform = row2Scale;
        row2Wrap.Visibility = channel.IsSingleMode ? Visibility.Collapsed : Visibility.Visible;
        mainStack.Children.Add(row2Wrap);

        cmbMode.SelectionChanged += (_, _) =>
        {
            if (_isInitializing) return;
            channel.ModeState = ControlModeStateMachine.ParseState(cmbMode.SelectedItem?.ToString());
            bool isSingle = channel.IsSingleMode;
            lblS1.Text = isSingle ? "S:" : "L:";

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            if (isSingle)
            {
                var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease };
                anim.Completed += (_, _) => { if (channel.IsSingleMode) row2Wrap.Visibility = Visibility.Collapsed; };
                row2Scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            }
            else
            {
                row2Wrap.Visibility = Visibility.Visible;
                row2Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
            }

            MarkDirty();
            TriggerCollectionLivePreview(col, channel);
        };

        card.Tag = (btnUp, btnDown, btnDel);
        card.Child = mainStack;
        return card;
    }

    private Grid BuildSourceRow(
        TextBlock label,
        string initialHex,
        Action<string> setHex,
        string initialSource,
        Action<string> setSource,
        List<string> sourceOptions,
        ChannelCollection col,
        AudioChannel channel)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });

        Grid.SetColumn(label, 0);
        grid.Children.Add(label);

        var swatch = new Border
        {
            Width = 22,
            Height = 22,
            Style = (Style)FindResource("ColorSwatchStyle"),
            Background = new SolidColorBrush(ParseWpfColor(initialHex, WpfColor.FromRgb(27, 59, 90))),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left
        };
        swatch.MouseLeftButtonDown += (_, _) => OpenColorPickerForSwatch(swatch, initialHex, setHex, col, channel);
        Grid.SetColumn(swatch, 1);
        grid.Children.Add(swatch);

        var cmb = new WpfComboBox
        {
            Height = 25,
            IsEditable = true,
            ItemTemplate = CreateSourceItemTemplate(),
            ItemsSource = BuildSourceDropdownItems(includeGroups: true),
            Text = initialSource,
            Margin = new Thickness(0, 0, 5, 0)
        };
        cmb.DropDownOpened += (_, _) =>
        {
            _detectedAudio = AudioProcessDetector.Scan();
            string cur = cmb.Text;
            cmb.ItemsSource = BuildSourceDropdownItems(includeGroups: true);
            cmb.Text = cur;
        };
        cmb.LostFocus += (_, _) =>
        {
            if (!_isInitializing) { setSource(cmb.Text.Trim()); MarkDirty(); TriggerCollectionLivePreview(col, channel); }
        };
        cmb.SelectionChanged += (_, _) =>
        {
            if (!_isInitializing && cmb.SelectedItem != null)
            {
                setSource(cmb.SelectedItem.ToString() ?? "");
                MarkDirty();
                TriggerCollectionLivePreview(col, channel);
            }
        };
        Grid.SetColumn(cmb, 2);
        grid.Children.Add(cmb);

        var btnBrowse = new WpfButton { Content = "Browse", Height = 25, Style = (Style)FindResource("ModernButtonStyle") };
        btnBrowse.Click += (_, _) =>
        {
            string? exe = BrowseForExecutable();
            if (!string.IsNullOrEmpty(exe))
            {
                cmb.Text = exe;
                setSource(exe);
                MarkDirty();
                TriggerCollectionLivePreview(col, channel);
            }
        };
        Grid.SetColumn(btnBrowse, 3);
        grid.Children.Add(btnBrowse);

        return grid;
    }

    private StackPanel BuildCollectionHotkeysContent(ChannelCollection col)
    {
        var sp = new StackPanel { Margin = new Thickness(2, 6, 2, 2) };

        sp.Children.Add(BuildKeybindRow("Fade Left / Down:", col.KeyDown, v => col.KeyDown = v));
        sp.Children.Add(BuildKeybindRow("Fade Right / Up:", col.KeyUp, v => col.KeyUp = v));
        sp.Children.Add(BuildKeybindRow("Mute Toggle:", col.KeyMute, v => col.KeyMute = v));

        var muteRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        muteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
        muteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        muteRow.Children.Add(new TextBlock { Text = "Mute Behavior:", Foreground = new SolidColorBrush(WpfColor.FromRgb(210, 210, 210)), VerticalAlignment = VerticalAlignment.Center });
        var cmbMute = new WpfComboBox { Height = 25, ItemsSource = GlobalMuteModeOptions, SelectedItem = string.IsNullOrWhiteSpace(col.MuteMode) ? "Cycle R → L" : col.MuteMode };
        cmbMute.SelectionChanged += (_, _) => { if (!_isInitializing) { col.MuteMode = cmbMute.SelectedItem?.ToString() ?? "Cycle R → L"; MarkDirty(); } };
        Grid.SetColumn(cmbMute, 1);
        muteRow.Children.Add(cmbMute);
        sp.Children.Add(muteRow);

        sp.Children.Add(BuildKeybindRow("Next Channel:", col.CycleNextKey, v => col.CycleNextKey = v));
        sp.Children.Add(BuildKeybindRow("Previous Channel:", col.CyclePrevKey, v => col.CyclePrevKey = v));

        return sp;
    }

    private Grid BuildKeybindRow(string label, int initialBinding, Action<int> onCommit)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        grid.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(WpfColor.FromRgb(210, 210, 210)), VerticalAlignment = VerticalAlignment.Center });

        var btn = new WpfButton
        {
            Content = KeybindHelper.FormatKeybind(initialBinding),
            Height = 25,
            Style = (Style)FindResource("ModernButtonStyle"),
            Tag = initialBinding
        };
        btn.Click += (_, _) => StartRecording(btn, onCommit);
        Grid.SetColumn(btn, 1);
        grid.Children.Add(btn);
        return grid;
    }

    private StackPanel BuildCollectionAppearanceContent(ChannelCollection col)
    {
        var sp = new StackPanel { Margin = new Thickness(2, 6, 2, 2) };

        var modeGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
        modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        modeGrid.Children.Add(new TextBlock { Text = "Carousel Mode:", Foreground = new SolidColorBrush(WpfColor.FromRgb(210, 210, 210)), VerticalAlignment = VerticalAlignment.Center });
        var cmbMode = new WpfComboBox { Height = 25, ItemsSource = new[] { "None", "Full", "Compact", "Minimal" }, SelectedItem = string.IsNullOrWhiteSpace(col.CarouselMode) ? "Full" : col.CarouselMode };
        Grid.SetColumn(cmbMode, 1);
        modeGrid.Children.Add(cmbMode);
        sp.Children.Add(modeGrid);

        var optionsPanel = new StackPanel();

        var styleGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        styleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
        styleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        styleGrid.Children.Add(new TextBlock { Text = "Switch Style:", Foreground = new SolidColorBrush(WpfColor.FromRgb(210, 210, 210)), VerticalAlignment = VerticalAlignment.Center });
        var cmbStyle = new WpfComboBox { Height = 25 };
        Grid.SetColumn(cmbStyle, 1);
        styleGrid.Children.Add(cmbStyle);
        optionsPanel.Children.Add(styleGrid);

        var checkRow = new UniformGrid { Columns = 2, Margin = new Thickness(0, 2, 0, 6) };
        var chkAlwaysPreviews = new WpfCheckBox { Content = "Always show idle previews", IsChecked = col.AlwaysShowPreviews };
        var chkAnim = new WpfCheckBox { Content = "Smooth switch animations", IsChecked = col.EnableCarouselAnimation };
        checkRow.Children.Add(chkAlwaysPreviews);
        checkRow.Children.Add(chkAnim);
        optionsPanel.Children.Add(checkRow);

        var bgRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        bgRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
        bgRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var chkBg = new WpfCheckBox { Content = "Carousel backdrop", IsChecked = col.CarouselBackgroundEnabled };
        var swatchBg = new Border
        {
            Height = 22,
            Style = (Style)FindResource("ColorSwatchStyle"),
            Background = new SolidColorBrush(ParseWpfColor(col.CarouselBackdropColor, WpfColor.FromRgb(15, 15, 18))),
            ToolTip = "Click to change carousel backdrop color"
        };
        swatchBg.MouseLeftButtonDown += (_, _) => OpenColorPickerForSwatch(swatchBg, col.CarouselBackdropColor, hex => col.CarouselBackdropColor = hex, col, null);
        Grid.SetColumn(chkBg, 0);
        Grid.SetColumn(swatchBg, 1);
        bgRow.Children.Add(chkBg);
        bgRow.Children.Add(swatchBg);
        optionsPanel.Children.Add(bgRow);

        var (openRow, sldOpen) = BuildSliderRow("Open Speed:", 5, 100, col.CarouselOpenSpeed, v => { col.CarouselOpenSpeed = v; MarkDirty(); TriggerCollectionLivePreview(col); });
        var (scrollRow, sldScroll) = BuildSliderRow("Scroll Speed:", 5, 100, col.CarouselAnimationSpeed, v => { col.CarouselAnimationSpeed = v; MarkDirty(); TriggerCollectionLivePreview(col); });
        optionsPanel.Children.Add(openRow);
        optionsPanel.Children.Add(scrollRow);

        var chkInvert = new WpfCheckBox { Content = "Invert carousel scroll direction", IsChecked = col.InvertCarouselScroll, Margin = new Thickness(0, 2, 0, 6) };
        chkInvert.Checked += (_, _) => { if (!_isInitializing) { col.InvertCarouselScroll = true; MarkDirty(); TriggerCollectionLivePreview(col); } };
        chkInvert.Unchecked += (_, _) => { if (!_isInitializing) { col.InvertCarouselScroll = false; MarkDirty(); TriggerCollectionLivePreview(col); } };
        optionsPanel.Children.Add(chkInvert);

        var orderRow = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        orderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
        orderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        orderRow.Children.Add(new TextBlock { Text = "Card Order:", Foreground = new SolidColorBrush(WpfColor.FromRgb(210, 210, 210)), VerticalAlignment = VerticalAlignment.Center });
        var cmbOrder = new WpfComboBox { Height = 25, ItemsSource = new[] { "Ascending", "Descending" }, SelectedItem = string.IsNullOrWhiteSpace(col.CardOrderDirection) ? "Ascending" : col.CardOrderDirection };
        cmbOrder.SelectionChanged += (_, _) => { if (!_isInitializing) { col.CardOrderDirection = cmbOrder.SelectedItem?.ToString() ?? "Ascending"; MarkDirty(); TriggerCollectionLivePreview(col); } };
        Grid.SetColumn(cmbOrder, 1);
        orderRow.Children.Add(cmbOrder);
        optionsPanel.Children.Add(orderRow);

        void RefreshModeControls()
        {
            string mode = cmbMode.SelectedItem?.ToString() ?? "Full";
            bool isNone = mode == "None";
            bool isFull = mode == "Full";
            bool isCompact = mode == "Compact";

            optionsPanel.Visibility = isNone ? Visibility.Collapsed : Visibility.Visible;
            if (isNone) return;

            bool prev = _isInitializing;
            _isInitializing = true;
            cmbStyle.ItemsSource = isFull ? CarouselStyleStateMachine.FullDisplayNames
                : (isCompact ? CarouselStyleStateMachine.CompactDisplayNames : CarouselStyleStateMachine.MinimalDisplayNames);
            cmbStyle.SelectedItem = isFull ? col.LastFullCarouselStyle
                : (isCompact ? col.LastCompactCarouselStyle : col.LastMinimalCarouselStyle);
            if (cmbStyle.SelectedIndex == -1 && cmbStyle.Items.Count > 0) cmbStyle.SelectedIndex = 0;

            var st = CarouselStyleStateMachine.ParseState(cmbStyle.SelectedItem?.ToString(), mode);
            bool canAnim = !CarouselStyleStateMachine.IsInstantCut(st);
            chkAnim.IsEnabled = canAnim;
            sldOpen.IsEnabled = canAnim && chkAnim.IsChecked == true;
            sldScroll.IsEnabled = canAnim && chkAnim.IsChecked == true;
            chkBg.Visibility = isFull ? Visibility.Visible : Visibility.Collapsed;
            openRow.Visibility = isFull ? Visibility.Visible : Visibility.Collapsed;
            _isInitializing = prev;
        }

        cmbMode.SelectionChanged += (_, _) => { if (!_isInitializing) { col.CarouselMode = cmbMode.SelectedItem?.ToString() ?? "Full"; RefreshModeControls(); MarkDirty(); TriggerCollectionLivePreview(col); } };
        cmbStyle.SelectionChanged += (_, _) =>
        {
            if (_isInitializing) return;
            string mode = cmbMode.SelectedItem?.ToString() ?? "Full";
            var st = CarouselStyleStateMachine.ParseState(cmbStyle.SelectedItem?.ToString(), mode);
            string stName = CarouselStyleStateMachine.ToDisplayName(st);
            col.CarouselMotionStyle = stName;
            if (mode == "Full") col.LastFullCarouselStyle = stName;
            else if (mode == "Compact") col.LastCompactCarouselStyle = stName;
            else col.LastMinimalCarouselStyle = stName;
            RefreshModeControls();
            MarkDirty();
            TriggerCollectionLivePreview(col, forceTrigger: true);
        };
        chkAlwaysPreviews.Checked += (_, _) => { if (!_isInitializing) { col.AlwaysShowPreviews = true; MarkDirty(); TriggerCollectionLivePreview(col); } };
        chkAlwaysPreviews.Unchecked += (_, _) => { if (!_isInitializing) { col.AlwaysShowPreviews = false; MarkDirty(); TriggerCollectionLivePreview(col); } };
        chkAnim.Checked += (_, _) => { if (!_isInitializing) { col.EnableCarouselAnimation = true; RefreshModeControls(); MarkDirty(); TriggerCollectionLivePreview(col); } };
        chkAnim.Unchecked += (_, _) => { if (!_isInitializing) { col.EnableCarouselAnimation = false; RefreshModeControls(); MarkDirty(); TriggerCollectionLivePreview(col); } };
        chkBg.Checked += (_, _) => { if (!_isInitializing) { col.CarouselBackgroundEnabled = true; MarkDirty(); TriggerCollectionLivePreview(col); } };
        chkBg.Unchecked += (_, _) => { if (!_isInitializing) { col.CarouselBackgroundEnabled = false; MarkDirty(); TriggerCollectionLivePreview(col); } };

        RefreshModeControls();
        sp.Children.Add(optionsPanel);
        return sp;
    }

    private void AttachEditableSliderTextBox(Slider sld, WpfTextBox txt, string suffix)
    {
        void CommitText()
        {
            string raw = (txt.Text ?? "").Replace("%", "").Trim();
            if (int.TryParse(raw, out int parsed))
            {
                int clamped = Math.Clamp(parsed, (int)sld.Minimum, (int)sld.Maximum);
                sld.Value = clamped;
                txt.Text = $"{clamped}{suffix}";
            }
            else
            {
                txt.Text = $"{(int)sld.Value}{suffix}";
            }
        }

        txt.GotKeyboardFocus += (_, _) => txt.SelectAll();
        txt.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!txt.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                txt.Focus();
            }
        };
        txt.LostFocus += (_, _) => CommitText();
        txt.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { CommitText(); Keyboard.ClearFocus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { txt.Text = $"{(int)sld.Value}{suffix}"; Keyboard.ClearFocus(); e.Handled = true; }
        };
    }

    private (Grid row, Slider slider) BuildSliderRow(string label, int min, int max, int val, Action<int> onChanged)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(50) });

        grid.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(WpfColor.FromRgb(210, 210, 210)), VerticalAlignment = VerticalAlignment.Center });
        var sld = new Slider
        {
            Minimum = min, Maximum = max, Value = Math.Clamp(val, min, max),
            VerticalAlignment = VerticalAlignment.Center, IsSnapToTickEnabled = true, TickFrequency = 1,
            IsMoveToPointEnabled = true
        };
        AttachClickAndDragSlider(sld);
        var txt = new WpfTextBox
        {
            Text = $"{(int)sld.Value}", Height = 24, Margin = new Thickness(6, 0, 0, 0),
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Right,
            Padding = new Thickness(4, 1, 4, 1), FontWeight = FontWeights.SemiBold
        };
        AttachEditableSliderTextBox(sld, txt, "");

        sld.ValueChanged += (_, _) =>
        {
            if (!txt.IsKeyboardFocusWithin) txt.Text = $"{(int)sld.Value}";
            if (!_isInitializing) onChanged((int)sld.Value);
        };
        Grid.SetColumn(sld, 1);
        Grid.SetColumn(txt, 2);
        grid.Children.Add(sld);
        grid.Children.Add(txt);
        return (grid, sld);
    }

    private sealed class SourceDropdownItem
    {
        public string Name { get; init; } = "";
        public ImageSource? Icon { get; init; }
        public string BadgeText { get; init; } = "";
        public WpfBrush BadgeForeground { get; init; } = WpfBrushes.Transparent;
        public WpfBrush BadgeBackground { get; init; } = WpfBrushes.Transparent;
        public WpfBrush BadgeBorder { get; init; } = WpfBrushes.Transparent;
        public Visibility BadgeVisibility => string.IsNullOrEmpty(BadgeText) ? Visibility.Collapsed : Visibility.Visible;

        // Ensures editable ComboBox displays the plain name in its TextBox
        public override string ToString() => Name;
    }

    private List<SourceDropdownItem> BuildSourceDropdownItems(bool includeGroups)
    {
        var rawNames = includeGroups ? GetAvailableSourceOptions() : GetExecutableSuggestions();
        var items = new List<SourceDropdownItem>(rawNames.Count);

        foreach (var name in rawNames)
        {
            (string text, WpfColor col) = ResolveTagInfo(name);
            items.Add(new SourceDropdownItem
            {
                Name = name,
                Icon = AppIconCache.ToWpfBitmapSource(AppIconCache.GetIconForSource(name, _draftSettings)),
                BadgeText = text,
                BadgeForeground = new SolidColorBrush(col),
                BadgeBackground = new SolidColorBrush(WpfColor.FromArgb(52, col.R, col.G, col.B)),
                BadgeBorder = new SolidColorBrush(WpfColor.FromArgb(115, col.R, col.G, col.B))
            });
        }
        return items;
    }

    private (string Text, WpfColor Color) ResolveTagInfo(string item)
    {
        if (string.IsNullOrWhiteSpace(item))
            return ("", Colors.Transparent);
        if (item.StartsWith("Group: ", StringComparison.OrdinalIgnoreCase))
            return ("GROUP", WpfColor.FromRgb(180, 140, 255));
        if (_detectedAudio.PlayingAudio.Contains(item))
            return ("PLAYING AUDIO", WpfColor.FromRgb(75, 220, 130));
        if (_detectedAudio.ActiveAudioSessions.Contains(item))
            return ("AUDIO MIXER", WpfColor.FromRgb(80, 185, 255));
        if (_draftSettings.RecentPrograms.Contains(item, StringComparer.OrdinalIgnoreCase))
            return ("RECENT", WpfColor.FromRgb(210, 175, 95));
        if (_detectedAudio.RunningWindowedApps.Contains(item))
            return ("RUNNING APP", WpfColor.FromRgb(160, 160, 160));

        return ("", Colors.Transparent);
    }

    private DataTemplate CreateSourceItemTemplate()
    {
        var template = new DataTemplate(typeof(SourceDropdownItem));

        var gridFactory = new FrameworkElementFactory(typeof(Grid));
        gridFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 0, 1));

        var col0 = new FrameworkElementFactory(typeof(ColumnDefinition));
        col0.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);
        var col1 = new FrameworkElementFactory(typeof(ColumnDefinition));
        col1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        var col2 = new FrameworkElementFactory(typeof(ColumnDefinition));
        col2.SetValue(ColumnDefinition.WidthProperty, GridLength.Auto);

        gridFactory.AppendChild(col0);
        gridFactory.AppendChild(col1);
        gridFactory.AppendChild(col2);

        var imgFactory = new FrameworkElementFactory(typeof(WpfImage));
        imgFactory.SetValue(FrameworkElement.WidthProperty, 16.0);
        imgFactory.SetValue(FrameworkElement.HeightProperty, 16.0);
        imgFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
        imgFactory.SetBinding(WpfImage.SourceProperty, new System.Windows.Data.Binding(nameof(SourceDropdownItem.Icon)));
        imgFactory.SetValue(Grid.ColumnProperty, 0);
        gridFactory.AppendChild(imgFactory);

        var nameFactory = new FrameworkElementFactory(typeof(TextBlock));
        nameFactory.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(SourceDropdownItem.Name)));
        nameFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        nameFactory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        nameFactory.SetValue(Grid.ColumnProperty, 1);
        gridFactory.AppendChild(nameFactory);

        var badgeBorder = new FrameworkElementFactory(typeof(Border));
        badgeBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        badgeBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        badgeBorder.SetValue(Border.PaddingProperty, new Thickness(6, 1, 6, 1));
        badgeBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0));
        badgeBorder.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        badgeBorder.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding(nameof(SourceDropdownItem.BadgeVisibility)));
        badgeBorder.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(SourceDropdownItem.BadgeBackground)));
        badgeBorder.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding(nameof(SourceDropdownItem.BadgeBorder)));
        badgeBorder.SetValue(Grid.ColumnProperty, 2);

        var badgeText = new FrameworkElementFactory(typeof(TextBlock));
        badgeText.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(SourceDropdownItem.BadgeText)));
        badgeText.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(SourceDropdownItem.BadgeForeground)));
        badgeText.SetValue(TextBlock.FontSizeProperty, 10.0);
        badgeText.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        badgeBorder.AppendChild(badgeText);

        gridFactory.AppendChild(badgeBorder);
        template.VisualTree = gridFactory;
        return template;
    }

    // ==================== GROUPS TAB ====================

    private void BtnAddGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_isAnimating) return;
        var newGroup = new ProgramGroup
        {
            GroupName = $"Group {_draftSettings.Groups.Count + 1}",
            Executables = new List<string> { "" }
        };
        _draftSettings.Groups.Add(newGroup);
        MarkDirty();

        var card = BuildGroupCard(newGroup, GetExecutableSuggestions());
        GroupsHost.Children.Add(card);
        AnimateSlideIn(card);
    }

    private void RebuildGroupsUI()
    {
        GroupsHost.Children.Clear();
        var exeSuggestions = GetExecutableSuggestions();
        foreach (var group in _draftSettings.Groups)
        {
            if (group.Executables.Count == 0) group.Executables.Add("");
            GroupsHost.Children.Add(BuildGroupCard(group, exeSuggestions));
        }
    }

    private Border BuildGroupCard(ProgramGroup group, List<string> exeSuggestions)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(WpfColor.FromRgb(48, 48, 48)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(66, 66, 66)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var stack = new StackPanel();
        var appsStack = new StackPanel();

        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var img = new WpfImage { Width = 32, Height = 32, Source = AppIconCache.ToWpfBitmapSource(AppIconCache.GetIconForGroup(group)) };
        var iconBorder = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(WpfColor.FromRgb(36, 36, 40)),
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(82, 82, 88)), BorderThickness = new Thickness(1),
            Child = img, Cursor = WpfCursors.Hand, HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            ToolTip = "Click to choose a group icon (Default presets or Custom icon)"
        };
        iconBorder.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowGroupIconContextMenu(group, iconBorder, img);
        };
        Grid.SetColumn(iconBorder, 0);
        header.Children.Add(iconBorder);

        var txtName = new WpfTextBox { Text = group.GroupName, Height = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        txtName.TextChanged += (_, _) => { if (!_isInitializing) { group.GroupName = txtName.Text.Trim(); MarkDirty(); } };
        Grid.SetColumn(txtName, 1);
        header.Children.Add(txtName);

        var btnDelGroup = new WpfButton { Content = "Delete Group", Height = 26, Style = (Style)FindResource("DangerButtonStyle") };
        btnDelGroup.Click += (_, _) =>
        {
            if (_isAnimating) return;
            AnimateSlideOutAndRemove(card, () =>
            {
                _draftSettings.Groups.Remove(group);
                GroupsHost.Children.Remove(card);
                MarkDirty();
                PushLivePreviewIfActive();
            });
        };
        Grid.SetColumn(btnDelGroup, 2);
        header.Children.Add(btnDelGroup);
        stack.Children.Add(header);

        for (int i = 0; i < group.Executables.Count; i++)
        {
            appsStack.Children.Add(BuildGroupAppRow(group, i, appsStack, exeSuggestions));
        }
        RefreshGroupAppRemoveButtons(group, appsStack);
        stack.Children.Add(appsStack);

        var btnAddApp = new WpfButton { Content = "+ Add App", Width = 100, Height = 25, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), Style = (Style)FindResource("ModernButtonStyle") };
        btnAddApp.Click += (_, _) =>
        {
            if (_isAnimating) return;
            group.Executables.Add("");
            MarkDirty();
            var row = BuildGroupAppRow(group, group.Executables.Count - 1, appsStack, GetExecutableSuggestions());
            appsStack.Children.Add(row);
            AnimateSlideIn(row);
            RefreshGroupAppRemoveButtons(group, appsStack);
        };
        stack.Children.Add(btnAddApp);

        card.Child = stack;
        return card;
    }

    private static void AttachClickAndDragSlider(Slider sld)
    {
        bool isDragging = false;

        void SetFromMouse(System.Windows.Input.MouseEventArgs e)
        {
            const double thumbHalf = 6.0;
            double trackW = Math.Max(1.0, sld.ActualWidth - (thumbHalf * 2.0));
            double ratio = Math.Clamp((e.GetPosition(sld).X - thumbHalf) / trackW, 0.0, 1.0);
            double val = sld.Minimum + ratio * (sld.Maximum - sld.Minimum);
            sld.Value = sld.IsSnapToTickEnabled ? Math.Round(val) : val;
        }

        sld.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (!sld.IsEnabled) return;
            isDragging = true;
            sld.Focus();
            Mouse.Capture(sld);
            SetFromMouse(e);
            e.Handled = true;
        }), true);

        sld.MouseMove += (_, e) =>
        {
            if (isDragging && e.LeftButton == MouseButtonState.Pressed)
            {
                SetFromMouse(e);
            }
        };

        sld.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (isDragging)
            {
                isDragging = false;
                if (Mouse.Captured == sld) Mouse.Capture(null);
            }
        };

        sld.LostMouseCapture += (_, _) => isDragging = false;
    }

    private void RefreshGroupAppRemoveButtons(ProgramGroup group, StackPanel appsStack)
    {
        bool canRem = group.Executables.Count > 1;
        foreach (Grid row in appsStack.Children.OfType<Grid>())
        {
            if (row.Tag is WpfButton btn) btn.IsEnabled = canRem;
        }
    }

    private Grid BuildGroupAppRow(ProgramGroup group, int initialIdx, StackPanel appsStack, List<string> exeSuggestions)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

        int GetRowIndex() => appsStack.Children.IndexOf(row);

        var cmbExe = new WpfComboBox
        {
            Height = 25,
            IsEditable = true,
            ItemTemplate = CreateSourceItemTemplate(),
            ItemsSource = BuildSourceDropdownItems(includeGroups: false),
            Text = group.Executables[initialIdx],
            Margin = new Thickness(0, 0, 5, 0)
        };
        cmbExe.DropDownOpened += (_, _) =>
        {
            _detectedAudio = AudioProcessDetector.Scan();
            string cur = cmbExe.Text;
            cmbExe.ItemsSource = BuildSourceDropdownItems(includeGroups: false);
            cmbExe.Text = cur;
        };
        Grid.SetColumn(cmbExe, 0);
        row.Children.Add(cmbExe);

        var btnBrowse = new WpfButton { Content = "Browse", Height = 25, Margin = new Thickness(0, 0, 4, 0), Style = (Style)FindResource("ModernButtonStyle") };
        btnBrowse.Click += (_, _) =>
        {
            string? exe = BrowseForExecutable();
            int idx = GetRowIndex();
            if (!string.IsNullOrEmpty(exe) && idx >= 0 && idx < group.Executables.Count)
            {
                cmbExe.Text = exe;
                group.Executables[idx] = exe;
                MarkDirty();
            }
        };
        Grid.SetColumn(btnBrowse, 1);
        row.Children.Add(btnBrowse);

        var btnRem = new WpfButton { Content = CreateCloseXIcon(), Height = 25, Style = (Style)FindResource("DangerButtonStyle") };
        btnRem.Click += (_, _) =>
        {
            int idx = GetRowIndex();
            if (_isAnimating || idx < 0 || group.Executables.Count <= 1) return;
            AnimateSlideOutAndRemove(row, () =>
            {
                int cur = GetRowIndex();
                if (cur >= 0 && cur < group.Executables.Count) group.Executables.RemoveAt(cur);
                appsStack.Children.Remove(row);
                RefreshGroupAppRemoveButtons(group, appsStack);
                MarkDirty();
            });
        };
        Grid.SetColumn(btnRem, 2);
        row.Children.Add(btnRem);
        row.Tag = btnRem;

        return row;
    }

    private void ShowGroupIconContextMenu(ProgramGroup group, FrameworkElement anchor, WpfImage previewImg)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom
        };

        string currentPath = string.IsNullOrWhiteSpace(group.CustomIconPath) ? "preset:cards" : group.CustomIconPath.Trim();

        foreach (var (key, displayName) in AppIconCache.DefaultGroupIconPresets)
        {
            var bmpSrc = AppIconCache.ToWpfBitmapSource(AppIconCache.GetPresetIconPreview(key));
            var item = new MenuItem
            {
                Header = displayName,
                IsChecked = currentPath.Equals(key, StringComparison.OrdinalIgnoreCase),
                Icon = bmpSrc != null ? new WpfImage { Source = bmpSrc, Width = 16, Height = 16 } : null
            };
            string captured = key;
            item.Click += (_, _) =>
            {
                AppIconCache.InvalidateCustomIcon(group.CustomIconPath);
                group.CustomIconPath = captured;
                previewImg.Source = AppIconCache.ToWpfBitmapSource(AppIconCache.GetIconForGroup(group));
                MarkDirty();
                PushLivePreviewIfActive(forceTrigger: true);
            };
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());

        var browse = new MenuItem { Header = "Custom Icon Editor..." };
        browse.Click += (_, _) =>
        {
            var dlg = new CustomIconPickerWindow(_draftSettings, group.CustomIconPath) { Owner = this };
            if (dlg.ShowDialog() == true && !string.IsNullOrEmpty(dlg.SavedIconPath))
            {
                AppIconCache.InvalidateCustomIcon(group.CustomIconPath);
                group.CustomIconPath = dlg.SavedIconPath;
                previewImg.Source = AppIconCache.ToWpfBitmapSource(AppIconCache.GetIconForGroup(group));
                MarkDirty();
                PushLivePreviewIfActive(forceTrigger: true);
            }
        };
        menu.Items.Add(browse);
        menu.IsOpen = true;
    }

    // ==================== OVERLAY & BEHAVIOR EVENTS ====================

    private void RebuildMonitorRowsUI()
    {
        MonitorRowsHost.Children.Clear();
        Screen[] screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            Screen scr = screens[i];
            var cfg = _draftSettings.MonitorConfigs.FirstOrDefault(m => m.DeviceName.Equals(scr.DeviceName, StringComparison.OrdinalIgnoreCase));
            if (cfg == null)
            {
                cfg = new MonitorOverlayConfig { DeviceName = scr.DeviceName, Enabled = scr.Primary, Position = _draftSettings.OverlayPosition };
                _draftSettings.MonitorConfigs.Add(cfg);
            }

            var (physW, physH) = GetPhysicalMonitorResolution(scr);
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(225) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var chk = new WpfCheckBox { Content = $"Monitor {i + 1}{(scr.Primary ? " (Primary)" : "")} [{physW}×{physH}]", IsChecked = cfg.Enabled };
            var cmb = new WpfComboBox { Height = 25, ItemsSource = ScreenPositions, SelectedItem = cfg.Position, IsEnabled = cfg.Enabled };

            chk.Checked += (_, _) => { cfg.Enabled = true; cmb.IsEnabled = true; MarkDirty(); PushLivePreviewIfActive(); };
            chk.Unchecked += (_, _) => { cfg.Enabled = false; cmb.IsEnabled = false; MarkDirty(); PushLivePreviewIfActive(); };
            cmb.SelectionChanged += (_, _) =>
            {
                if (_isInitializing) return;
                cfg.Position = cmb.SelectedItem?.ToString() ?? "Bottom Center";
                if (scr.Primary) _draftSettings.OverlayPosition = cfg.Position;
                MarkDirty();
                PushLivePreviewIfActive();
            };

            Grid.SetColumn(chk, 0);
            Grid.SetColumn(cmb, 1);
            row.Children.Add(chk);
            row.Children.Add(cmb);
            MonitorRowsHost.Children.Add(row);
        }
    }

    private void BtnTestOverlay_Click(object sender, RoutedEventArgs e) => PushLivePreviewIfActive(forceTrigger: true);

    private void OverlayControl_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _draftSettings.KeepOverlayOnWhileSettingsOpen = ChkPinOverlay.IsChecked == true;
        _draftSettings.OverlayIdentityMode = CmbIdentityMode.SelectedItem?.ToString() ?? "Both";
        _draftSettings.OverlayLevelMode = CmbLevelMode.SelectedItem?.ToString() ?? "Both";
        _draftSettings.UseSourceBackgroundColors = ChkUseSourceBg.IsChecked == true;
        _draftSettings.FadeBgColorWithVolume = ChkFadeBgWithVolume.IsChecked == true;
        ChkFadeBgWithVolume.IsEnabled = _draftSettings.UseSourceBackgroundColors;
        MarkDirty();
        _context.NotifySettingsWindowState(true, _draftSettings);
        PushLivePreviewIfActive();
    }

    private void SldOverlayOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtOpacityVal == null) return;
        if (!TxtOpacityVal.IsKeyboardFocusWithin) TxtOpacityVal.Text = $"{(int)SldOverlayOpacity.Value}%";
        if (!_isInitializing) { MarkDirty(); PushLivePreviewIfActive(); }
    }

    private void SwatchUnmuted_Click(object sender, MouseButtonEventArgs e) =>
        OpenColorPickerForSwatch(SwatchUnmuted, _draftSettings.UnmutedColor, hex => _draftSettings.UnmutedColor = hex, null, null);

    private void SwatchMuted_Click(object sender, MouseButtonEventArgs e) =>
        OpenColorPickerForSwatch(SwatchMuted, _draftSettings.MutedColor, hex => _draftSettings.MutedColor = hex, null, null);

    private void ChkFollowMonitor_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _draftSettings.FollowActiveMonitor = ChkFollowMonitor.IsChecked == true;
        MonitorRowsHost.IsEnabled = !_draftSettings.FollowActiveMonitor;
        MarkDirty();
        PushLivePreviewIfActive();
    }

    private void BehaviorPreview_Changed(object sender, EventArgs e)
    {
        if (!_isInitializing) { MarkDirty(); PushLivePreviewIfActive(); }
    }

    private void BehaviorDirty_Changed(object sender, EventArgs e)
    {
        if (!_isInitializing) MarkDirty();
    }

    private void SldStepSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtStepSizeVal == null) return;
        if (!TxtStepSizeVal.IsKeyboardFocusWithin) TxtStepSizeVal.Text = $"{(int)SldStepSize.Value}%";
        if (!_isInitializing) MarkDirty();
    }

    private void SldInterpSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtInterpSpeedVal == null) return;
        if (!TxtInterpSpeedVal.IsKeyboardFocusWithin) TxtInterpSpeedVal.Text = $"{(int)SldInterpSpeed.Value}";
        if (!_isInitializing) MarkDirty();
    }

    private void ChkInterpolation_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SldInterpSpeed.IsEnabled = ChkInterpolation.IsChecked == true;
        MarkDirty();
        PushLivePreviewIfActive();
    }

    // ==================== KEYBIND RECORDING ====================

    private void StartRecording(WpfButton btn, Action<int> onCommit)
    {
        if (_isRecording && _activeKeybindButton == btn) { CancelRecording(); return; }
        CancelRecording();
        _isRecording = true;
        _activeKeybindButton = btn;
        _activeKeyCommitCallback = onCommit;
        btn.Content = "Press keys... (Esc = Clear)";
        btn.Background = new SolidColorBrush(WpfColor.FromRgb(205, 95, 0));
    }

    private void CancelRecording()
    {
        if (!_isRecording) return;
        if (_activeKeybindButton != null)
        {
            int cur = _activeKeybindButton.Tag is int b ? b : 0;
            _activeKeybindButton.Content = KeybindHelper.FormatKeybind(cur);
            _activeKeybindButton.ClearValue(BackgroundProperty);
        }
        _isRecording = false;
        _activeKeybindButton = null;
        _activeKeyCommitCallback = null;
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_isRecording || _activeKeybindButton == null) return;
        e.Handled = true;

        Key key = (e.Key == Key.System) ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            _activeKeybindButton.Tag = 0;
            _activeKeyCommitCallback?.Invoke(0);
            MarkDirty();
            CancelRecording();
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
            return;

        int vk = KeyInterop.VirtualKeyFromKey(key);
        int mods = 0;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= (int)System.Windows.Forms.Keys.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= (int)System.Windows.Forms.Keys.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= (int)System.Windows.Forms.Keys.Shift;

        int binding = vk | mods;
        _activeKeybindButton.Tag = binding;
        _activeKeyCommitCallback?.Invoke(binding);
        MarkDirty();
        CancelRecording();
    }

    // ==================== COLOR PICKER & LIVE PREVIEW ====================

    private void OpenColorPickerForSwatch(Border swatch, string currentHex, Action<string> onColorChanged, ChannelCollection? ownerCol, AudioChannel? ownerChannel)
    {
        System.Drawing.Color original = System.Drawing.Color.FromArgb(27, 59, 90);
        try { original = System.Drawing.ColorTranslator.FromHtml(currentHex); } catch { }
        string originalHex = System.Drawing.ColorTranslator.ToHtml(original);
        bool isFirst = true;

        void Push(System.Drawing.Color liveCol, bool keepPinned)
        {
            string liveHex = $"#{liveCol.R:X2}{liveCol.G:X2}{liveCol.B:X2}";
            swatch.Background = new SolidColorBrush(WpfColor.FromRgb(liveCol.R, liveCol.G, liveCol.B));
            onColorChanged(liveHex);

            SyncDraftFields();
            var preview = _draftSettings.Clone();
            var targetCol = ownerCol ?? preview.Collections.FirstOrDefault();
            if (targetCol != null) preview.ApplyCollectionToActiveOverlayFields(targetCol, ownerChannel);

            _context.TriggerOverlayPreview(preview, isColorPickerLive: keepPinned, visualOnly: true, animateTransition: isFirst);
            isFirst = false;
        }

        var dlg = new ColorPickerWindow(original, _draftSettings, c => Push(c, true)) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            onColorChanged(dlg.SelectedHex);
            MarkDirty();
            Push(dlg.SelectedDrawingColor, false);
        }
        else
        {
            onColorChanged(originalHex);
            Push(original, false);
        }
    }

    private void TriggerCollectionLivePreview(ChannelCollection col, AudioChannel? targetChannel = null, bool forceTrigger = false)
    {
        if (_isInitializing) return;
        SyncDraftFields();
        if (!forceTrigger && !_draftSettings.KeepOverlayOnWhileSettingsOpen) return;

        var preview = _draftSettings.Clone();
        preview.ApplyCollectionToActiveOverlayFields(col, targetChannel);
        _context.TriggerOverlayPreview(preview, isColorPickerLive: false, visualOnly: true, animateTransition: forceTrigger);
    }

    private void PushLivePreviewIfActive(bool forceTrigger = false)
    {
        if (_isInitializing) return;
        SyncDraftFields();
        if (forceTrigger || _draftSettings.KeepOverlayOnWhileSettingsOpen)
        {
            _context.TriggerOverlayPreview(_draftSettings, isColorPickerLive: false, visualOnly: false, animateTransition: forceTrigger);
        }
    }

    private void SyncDraftFields()
    {
        int ParseInt(string s, int def) => int.TryParse(s, out int v) ? v : def;

        _draftSettings.OverlayPosition = CmbPosition.SelectedItem?.ToString() ?? _draftSettings.OverlayPosition;
        _draftSettings.PopupDurationMs = Math.Clamp(ParseInt(TxtPopupDuration.Text, 2500), 500, 10000);
        _draftSettings.OverlayPosition = CmbPosition.SelectedItem?.ToString() ?? _draftSettings.OverlayPosition;
        _draftSettings.PopupDurationMs = Math.Clamp(ParseInt(TxtPopupDuration.Text, 2500), 500, 10000);
        _draftSettings.OverlayMaxFps = (CmbMaxFps.SelectedItem?.ToString()) switch
        {
            "30 FPS" => 30,
            "60 FPS" => 60,
            "120 FPS" => 120,
            "144 FPS" => 144,
            _ => 0
        };
        _draftSettings.OverlayOpacity = (int)SldOverlayOpacity.Value;
        _draftSettings.OverlayWidth = Math.Clamp(ParseInt(TxtWidth.Text, 360), 120, 2000);
        _draftSettings.OverlayHeight = Math.Clamp(ParseInt(TxtHeight.Text, 80), 50, 1000);
        _draftSettings.EnableInterpolation = ChkInterpolation.IsChecked == true;
        _draftSettings.InterpolationSpeed = (int)SldInterpSpeed.Value;
        _draftSettings.StepSize = (int)SldStepSize.Value;
        _draftSettings.EnableEqualizationBuffer = ChkBuffer.IsChecked == true;
        _draftSettings.RunOnStartup = ChkStartup.IsChecked == true;
        _draftSettings.RememberVolumeOnStartup = ChkRememberVolume.IsChecked == true;

        var firstCol = _draftSettings.Collections.FirstOrDefault();
        if (firstCol != null) _draftSettings.ApplyCollectionToActiveOverlayFields(firstCol);
    }

    // ==================== SAVE / REVERT / HELPERS ====================

    private void BtnRevert_Click(object sender, RoutedEventArgs e)
    {
        _draftSettings = _savedSettingsSnapshot.Clone();
        LoadSettingsIntoUI(_draftSettings);
        MarkClean();
        _context.NotifySettingsWindowState(true, _draftSettings);
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        _draftSettings.EnsureCollectionsInitialized();
        for (int cIdx = 0; cIdx < _draftSettings.Collections.Count; cIdx++)
        {
            var col = _draftSettings.Collections[cIdx];
            string title = string.IsNullOrWhiteSpace(col.Name) ? $"Collection #{cIdx + 1}" : col.Name;
            for (int i = 0; i < col.Channels.Count; i++)
            {
                var ch = col.Channels[i];
                if (!string.IsNullOrWhiteSpace(ch.Source1) && !ch.Source1.StartsWith("Group: ", StringComparison.OrdinalIgnoreCase))
                {
                    ch.Source1 = AppSettings.NormalizeExeName(ch.Source1);
                    _draftSettings.RecordProgramHistory(ch.Source1);
                }
                if (!ch.IsSingleMode && !string.IsNullOrWhiteSpace(ch.Source2) && !ch.Source2.StartsWith("Group: ", StringComparison.OrdinalIgnoreCase))
                {
                    ch.Source2 = AppSettings.NormalizeExeName(ch.Source2);
                    _draftSettings.RecordProgramHistory(ch.Source2);
                }
                if (!ch.IsSingleMode && !string.IsNullOrWhiteSpace(ch.Source1) && !string.IsNullOrWhiteSpace(ch.Source2))
                {
                    if (ch.Source1.Equals(ch.Source2, StringComparison.OrdinalIgnoreCase))
                    {
                        WpfMessageBox.Show(this, $"{title} Channel #{i + 1} has the same source ({ch.Source1}) on both sides.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    var overlaps = _draftSettings.GetOverlappingExecutables(ch.Source1, ch.Source2);
                    if (overlaps.Count > 0)
                    {
                        WpfMessageBox.Show(this, $"{title} Channel #{i + 1} has overlapping apps:\n• {string.Join("\n• ", overlaps)}", "Duplicate Software", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
            }
        }

        SyncDraftFields();

        foreach (var group in _draftSettings.Groups)
        {
            group.Executables = group.Executables
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(AppSettings.NormalizeExeName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var exe in group.Executables) _draftSettings.RecordProgramHistory(exe);
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
            string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? "";
            if (_draftSettings.RunOnStartup) key?.SetValue("AudioCrossfader", $"\"{exePath}\"");
            else key?.DeleteValue("AudioCrossfader", false);
        }
        catch { }

        _savedSettingsSnapshot = _draftSettings.Clone();
        _context.SaveSettings(_draftSettings);
        MarkClean();
    }

    private string? BrowseForExecutable()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select an Application (.exe)",
            Filter = "Applications (*.exe)|*.exe|All Files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) == true)
        {
            string exe = AppSettings.NormalizeExeName(dlg.FileName);
            if (!string.IsNullOrEmpty(exe))
            {
                _draftSettings.RecordProgramHistory(exe, dlg.FileName);
                _detectedAudio = AudioProcessDetector.Scan();
                return exe;
            }
        }
        return null;
    }

    private List<string> GetExecutableSuggestions() =>
        _detectedAudio.PlayingAudio
            .Concat(_detectedAudio.ActiveAudioSessions)
            .Concat(_draftSettings.RecentPrograms)
            .Concat(_detectedAudio.RunningWindowedApps)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private List<string> GetAvailableSourceOptions() =>
        _draftSettings.Groups
            .Where(g => !string.IsNullOrWhiteSpace(g.GroupName))
            .Select(g => $"Group: {g.GroupName}")
            .Concat(GetExecutableSuggestions())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static (int width, int height) GetPhysicalMonitorResolution(Screen scr)
    {
        try
        {
            DEVMODE dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
            if (EnumDisplaySettings(scr.DeviceName, ENUM_CURRENT_SETTINGS, ref dm) && dm.dmPelsWidth > 0 && dm.dmPelsHeight > 0)
                return (dm.dmPelsWidth, dm.dmPelsHeight);
        }
        catch { }
        return (scr.Bounds.Width, scr.Bounds.Height);
    }

    private static WpfColor ParseWpfColor(string hex, WpfColor fallback)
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

    private void MarkDirty()
    {
        if (_isInitializing) return;
        LblStatus.Foreground = new SolidColorBrush(WpfColor.FromRgb(255, 200, 90));
        LblStatus.Text = "● Unsaved changes";
    }

    private void MarkClean()
    {
        LblStatus.Foreground = new SolidColorBrush(WpfColor.FromRgb(95, 215, 135));
        LblStatus.Text = "✓ All settings saved";
    }
}