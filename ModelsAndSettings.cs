using System.Drawing;
using System.IO;
using System.Text.Json.Serialization;

public enum SettingsTabState
{
    Sources = 0,
    Groups = 1,
    Overlay = 2,
    Behavior = 3
}

public enum ControlModeState
{
    Volume,
    Balance,
    Crossfade
}

public sealed class StateMachine<TState> where TState : struct, Enum
{
    private readonly Dictionary<TState, Action?> _onEnter = new();
    private readonly Dictionary<TState, Action?> _onExit = new();

    public TState CurrentState { get; private set; }

    public StateMachine(TState initialState)
    {
        CurrentState = initialState;
    }

    public void ConfigureState(TState state, Action? onEnter = null, Action? onExit = null)
    {
        _onEnter[state] = onEnter;
        _onExit[state] = onExit;
    }

    public bool TransitionTo(TState nextState, bool force = false)
    {
        if (!force && EqualityComparer<TState>.Default.Equals(CurrentState, nextState))
            return false;

        if (_onExit.TryGetValue(CurrentState, out var exitAction))
            exitAction?.Invoke();

        CurrentState = nextState;

        if (_onEnter.TryGetValue(CurrentState, out var enterAction))
            enterAction?.Invoke();

        return true;
    }
}

public static class ControlModeStateMachine
{
    public static ControlModeState ParseState(string? rawMode)
    {
        if (string.Equals(rawMode, "Volume", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rawMode, "Standard Volume", StringComparison.OrdinalIgnoreCase))
        {
            return ControlModeState.Volume;
        }

        if (string.Equals(rawMode, "Crossfade", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rawMode, "True Crossfade", StringComparison.OrdinalIgnoreCase))
        {
            return ControlModeState.Crossfade;
        }

        return ControlModeState.Balance;
    }

    public static string ToDisplayName(ControlModeState state) => state switch
    {
        ControlModeState.Volume => "Volume",
        ControlModeState.Crossfade => "Crossfade",
        _ => "Balance"
    };

    public static bool IsSingleSource(ControlModeState state) => state == ControlModeState.Volume;

    public static float GetBaseDirectionSign(ControlModeState state) =>
        state == ControlModeState.Volume ? 1.0f : -1.0f;

    public static int GetTargetCardHeight(ControlModeState state, bool isCarouselList) => state switch
    {
        ControlModeState.Volume => isCarouselList ? 68 : 144,
        _ => isCarouselList ? 100 : 176
    };

    public static (float vol1, float vol2) EvaluateVolumes(ControlModeState state, float position)
    {
        float pos = Math.Clamp(position, 0.0f, 1.0f);
        return state switch
        {
            ControlModeState.Volume => (pos, 0.0f),
            ControlModeState.Crossfade => (pos, 1.0f - pos),
            _ => (
                pos >= 0.5f ? 1.0f : (pos * 2.0f),
                pos >= 0.5f ? (1.0f - ((pos - 0.5f) * 2.0f)) : 1.0f
            )
        };
    }
}

public static class CarouselStyleStateMachine
{
    public static object[] FullDisplayNames => CarouselStyleRegistry.GetDisplayNames(CarouselCategory.Full);
    public static object[] CompactDisplayNames => CarouselStyleRegistry.GetDisplayNames(CarouselCategory.Compact);
    public static object[] MinimalDisplayNames => CarouselStyleRegistry.GetDisplayNames(CarouselCategory.Minimal);

    public static ICarouselStyle? ParseState(string? rawStyle, string? modeHint = null) =>
        CarouselStyleRegistry.Resolve(rawStyle, modeHint);

    public static string ToDisplayName(ICarouselStyle? style) =>
        style?.DisplayName ?? (FullDisplayNames.FirstOrDefault()?.ToString() ?? "3D Floating Pills");

    public static bool IsWideCarousel(ICarouselStyle? style) => style?.Category == CarouselCategory.Full;
    public static bool IsCompactCarousel(ICarouselStyle? style) => style?.Category == CarouselCategory.Compact;
    public static bool IsMinimalCarousel(ICarouselStyle? style) => style?.Category == CarouselCategory.Minimal;
    public static bool IsInstantCut(ICarouselStyle? style) => style?.IsInstantCut ?? true;
}

public readonly struct BadgeInfo
{
    public string Text { get; }
    public Color Color { get; }

    public BadgeInfo(string text, Color color)
    {
        Text = text;
        Color = color;
    }
}

public class ProgramGroup
{
    public string GroupName { get; set; } = "";
    public string CustomIconPath { get; set; } = "";
    public List<string> Executables { get; set; } = new List<string>();

    public ProgramGroup Clone()
    {
        return new ProgramGroup
        {
            GroupName = this.GroupName,
            CustomIconPath = this.CustomIconPath,
            Executables = new List<string>(this.Executables)
        };
    }
}

public class MonitorOverlayConfig
{
    public string DeviceName { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string Position { get; set; } = "Bottom Center";

    public MonitorOverlayConfig Clone()
    {
        return new MonitorOverlayConfig
        {
            DeviceName = this.DeviceName,
            Enabled = this.Enabled,
            Position = this.Position
        };
    }
}

public class ChannelCollection
{
    public string Name { get; set; } = "Collection 1";

    [JsonPropertyName("Pairs")]
    public List<AudioChannel> Channels { get; set; } = new List<AudioChannel>();

    // Per-Collection Hotkeys
    public int KeyUp { get; set; } = 0;
    public int KeyDown { get; set; } = 0;
    public int KeyMute { get; set; } = 0;
    public string MuteMode { get; set; } = "Cycle R → L";
    public int CycleNextKey { get; set; } = 0;
    public int CyclePrevKey { get; set; } = 0;

    // Per-Collection Carousel Appearance & Behavior
    public string CarouselMode { get; set; } = "Full"; // "None", "Full", "Compact", "Minimal"
    public string CarouselMotionStyle { get; set; } = "3D Floating Pills";
    public string LastFullCarouselStyle { get; set; } = "3D Floating Pills";
    public string LastCompactCarouselStyle { get; set; } = "Top/Bottom Preview Morph";
    public string LastMinimalCarouselStyle { get; set; } = "Side Preview Morph";

    public bool AlwaysShowPreviews { get; set; } = false;
    public bool EnableCarouselAnimation { get; set; } = true;
    public bool CarouselBackgroundEnabled { get; set; } = true;
    public string CarouselBackdropColor { get; set; } = "#0F0F12";
    public int CarouselOpenSpeed { get; set; } = 55;
    public int CarouselAnimationSpeed { get; set; } = 55;
    public bool InvertCarouselScroll { get; set; } = false;
    public string CardOrderDirection { get; set; } = "Ascending";

    public ChannelCollection Clone()
    {
        return new ChannelCollection
        {
            Name = this.Name,
            Channels = this.Channels.Select(c => c.Clone()).ToList(),
            KeyUp = this.KeyUp,
            KeyDown = this.KeyDown,
            KeyMute = this.KeyMute,
            MuteMode = this.MuteMode,
            CycleNextKey = this.CycleNextKey,
            CyclePrevKey = this.CyclePrevKey,
            CarouselMode = this.CarouselMode,
            CarouselMotionStyle = this.CarouselMotionStyle,
            LastFullCarouselStyle = this.LastFullCarouselStyle,
            LastCompactCarouselStyle = this.LastCompactCarouselStyle,
            LastMinimalCarouselStyle = this.LastMinimalCarouselStyle,
            AlwaysShowPreviews = this.AlwaysShowPreviews,
            EnableCarouselAnimation = this.EnableCarouselAnimation,
            CarouselBackgroundEnabled = this.CarouselBackgroundEnabled,
            CarouselBackdropColor = this.CarouselBackdropColor,
            CarouselOpenSpeed = this.CarouselOpenSpeed,
            CarouselAnimationSpeed = this.CarouselAnimationSpeed,
            InvertCarouselScroll = this.InvertCarouselScroll,
            CardOrderDirection = this.CardOrderDirection
        };
    }
}

public class AudioChannel
{
    public string Source1 { get; set; } = "";
    public string Color1Hex { get; set; } = "#0E0466";
    public string Source2 { get; set; } = "";
    public string Color2Hex { get; set; } = "#68021C";

    public string MuteMode { get; set; } = "Use Global";
    public bool UseCustomKeybinds { get; set; } = false;
    public int KeyUp { get; set; } = 0;
    public int KeyDown { get; set; } = 0;
    public int KeyMute { get; set; } = 0;

    public string ControlMode { get; set; } = "Volume";
    public bool InvertDirection { get; set; } = false;

    [JsonIgnore]
    public ControlModeState ModeState
    {
        get => ControlModeStateMachine.ParseState(ControlMode);
        set => ControlMode = ControlModeStateMachine.ToDisplayName(value);
    }

    [JsonIgnore]
    public bool IsVolumeMode => ModeState == ControlModeState.Volume;

    [JsonIgnore]
    public bool IsSingleMode => IsVolumeMode;

    [JsonIgnore]
    public bool IsBalanceMode => ModeState == ControlModeState.Balance;

    [JsonIgnore]
    public bool IsCrossfadeMode => ModeState == ControlModeState.Crossfade;

    public AudioChannel Clone()
    {
        return new AudioChannel
        {
            Source1 = this.Source1,
            Color1Hex = this.Color1Hex,
            Source2 = this.Source2,
            Color2Hex = this.Color2Hex,
            MuteMode = this.MuteMode,
            UseCustomKeybinds = this.UseCustomKeybinds,
            KeyUp = this.KeyUp,
            KeyDown = this.KeyDown,
            KeyMute = this.KeyMute,
            ControlMode = this.ControlMode,
            InvertDirection = this.InvertDirection
        };
    }
}

public readonly struct CycleDisplayItem
{
    public string Label1 { get; }
    public string RawSource1 { get; }
    public string Color1Hex { get; }
    public string Label2 { get; }
    public string RawSource2 { get; }
    public string Color2Hex { get; }
    public bool IsSingleSource { get; }

    public CycleDisplayItem(
        string label1, string rawSource1, string color1Hex,
        string label2, string rawSource2, string color2Hex,
        bool isSingleSource = false)
    {
        Label1 = label1;
        RawSource1 = rawSource1;
        Color1Hex = color1Hex;
        Label2 = label2;
        RawSource2 = rawSource2;
        Color2Hex = color2Hex;
        IsSingleSource = isSingleSource;
    }
}

public static class KeybindHelper
{
    public const int VkMask = 0x0000FFFF;

    public static int CreateBinding(System.Windows.Forms.Keys keyCode, System.Windows.Forms.Keys modifiers)
    {
        return (int)(keyCode & System.Windows.Forms.Keys.KeyCode) | (int)(modifiers & System.Windows.Forms.Keys.Modifiers);
    }

    public static int GetPrimaryVk(int binding) => binding & VkMask;

    public static bool HasCtrl(int binding) => ((System.Windows.Forms.Keys)binding & System.Windows.Forms.Keys.Control) == System.Windows.Forms.Keys.Control;
    public static bool HasAlt(int binding) => ((System.Windows.Forms.Keys)binding & System.Windows.Forms.Keys.Alt) == System.Windows.Forms.Keys.Alt;
    public static bool HasShift(int binding) => ((System.Windows.Forms.Keys)binding & System.Windows.Forms.Keys.Shift) == System.Windows.Forms.Keys.Shift;

    public static string FormatKeybind(int binding)
    {
        int vk = GetPrimaryVk(binding);
        if (vk == 0) return "None";

        List<string> parts = new List<string>();
        if (HasCtrl(binding)) parts.Add("Ctrl");
        if (HasAlt(binding)) parts.Add("Alt");
        if (HasShift(binding)) parts.Add("Shift");

        var key = (System.Windows.Forms.Keys)vk;
        string keyLabel = key switch
        {
            System.Windows.Forms.Keys.Up => "Up Arrow",
            System.Windows.Forms.Keys.Down => "Down Arrow",
            System.Windows.Forms.Keys.Left => "Left Arrow",
            System.Windows.Forms.Keys.Right => "Right Arrow",
            System.Windows.Forms.Keys.Space => "Space",
            System.Windows.Forms.Keys.Return => "Enter",
            System.Windows.Forms.Keys.Back => "Backspace",
            System.Windows.Forms.Keys.Tab => "Tab",
            System.Windows.Forms.Keys.Escape => "Escape",
            System.Windows.Forms.Keys.Prior => "Page Up",
            System.Windows.Forms.Keys.Next => "Page Down",
            System.Windows.Forms.Keys.Oemplus => "Plus (+)",
            System.Windows.Forms.Keys.OemMinus => "Minus (-)",
            _ => key.ToString()
        };

        parts.Add(keyLabel);
        return string.Join(" + ", parts);
    }
}

public class AppSettings
{
    public const int MaxHistoryCount = 10;

    public bool RememberVolumeOnStartup { get; set; } = true;
    public Dictionary<string, float> SavedPairPositions { get; set; } = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

    public string Source1 { get; set; } = "chrome.exe";
    public string Source1Color { get; set; } = "#1B3B5A";
    public string Source2 { get; set; } = "firefox.exe";
    public string Source2Color { get; set; } = "#4A2040";

    public bool FollowActiveMonitor { get; set; } = false;
    public List<MonitorOverlayConfig> MonitorConfigs { get; set; } = new List<MonitorOverlayConfig>();
    public List<ProgramGroup> Groups { get; set; } = new List<ProgramGroup>();

    [JsonIgnore]
    public List<AudioChannel> CrossfadeCycleList { get; set; } = new List<AudioChannel>();

    public List<string> RecentPrograms { get; set; } = new List<string> { "chrome.exe", "firefox.exe" };
    public Dictionary<string, string> KnownExecutablePaths { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public bool RunOnStartup { get; set; } = false;

    public string GlobalMuteMode { get; set; } = "Cycle R → L";
    public int CrossfadeKeyUp { get; set; } = 0x7E;
    public int CrossfadeKeyMute { get; set; } = 0x7F;
    public int CrossfadeKeyDown { get; set; } = 0x80;

    public int QuickSwapKey { get; set; } = 0;
    public int CycleNextKey { get; set; } = 0;
    public int CyclePrevKey { get; set; } = 0;

    public string UnmutedColor { get; set; } = "#00A8FF";
    public string MutedColor { get; set; } = "#FF4757";
    public List<string> PinnedCustomColors { get; set; } = new List<string>();
    public List<string> RecentCustomColors { get; set; } = new List<string>();
    public List<string> RecentCustomIcons { get; set; } = new List<string>();
    public List<string> SavedCustomIcons { get; set; } = new List<string>();

    public List<ChannelCollection> Collections { get; set; } = new List<ChannelCollection>();
    public int ActiveCollectionIndex { get; set; } = 0;
    public string CarouselBackdropColor { get; set; } = "#0F0F12";

    public void EnsureCollectionsInitialized()
    {
        if (Collections != null && Collections.Count > 0)
            return;

        Collections = new List<ChannelCollection>
        {
            new ChannelCollection
            {
                Name = "Collection 1",
                Channels = new List<AudioChannel>
                {
                    new AudioChannel { Source1 = "chrome.exe", Color1Hex = "#1B3B5A", Source2 = "firefox.exe", Color2Hex = "#4A2040" }
                },
                KeyUp = CrossfadeKeyUp,
                KeyDown = CrossfadeKeyDown,
                KeyMute = CrossfadeKeyMute
            }
        };
    }

    public void ApplyCollectionToActiveOverlayFields(ChannelCollection col, AudioChannel? activeChannel = null)
    {
        var ch = activeChannel
            ?? col.Channels.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.Source1) && (p.IsSingleMode || !string.IsNullOrWhiteSpace(p.Source2)))
            ?? col.Channels.FirstOrDefault();

        if (ch != null)
        {
            Source1 = NormalizeExeName(ch.Source1);
            Source1Color = ch.Color1Hex;
            Source2 = ch.IsSingleMode ? "" : NormalizeExeName(ch.Source2);
            Source2Color = ch.Color2Hex;
            ActiveControlMode = ch.ControlMode;
        }

        CrossfadeCycleList = col.Channels.Select(p => p.Clone()).ToList();
        CarouselMode = col.CarouselMode;
        CarouselMotionStyle = col.CarouselMotionStyle;
        LastFullCarouselStyle = col.LastFullCarouselStyle;
        LastCompactCarouselStyle = col.LastCompactCarouselStyle;
        LastMinimalCarouselStyle = col.LastMinimalCarouselStyle;
        NeighborPreviewVisibility = col.AlwaysShowPreviews ? "Always" : "While Switching";
        CompactShowNeighborPreviews = true;
        EnableCarouselAnimation = col.EnableCarouselAnimation;
        CarouselBackgroundEnabled = col.CarouselBackgroundEnabled;
        CarouselBackdropColor = col.CarouselBackdropColor;
        CarouselOpenSpeed = col.CarouselOpenSpeed;
        CarouselAnimationSpeed = col.CarouselAnimationSpeed;
        InvertCarouselScroll = col.InvertCarouselScroll;
        CardOrderDirection = col.CardOrderDirection;
    }

    public void RecordCustomColorHistory(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return;
        string norm = hex.Trim().ToUpperInvariant();
        if (!norm.StartsWith("#")) norm = "#" + norm;

        if (PinnedCustomColors.Any(c => c.Equals(norm, StringComparison.OrdinalIgnoreCase)))
            return;

        RecentCustomColors.RemoveAll(c => c.Equals(norm, StringComparison.OrdinalIgnoreCase));
        RecentCustomColors.Insert(0, norm);

        int maxRecent = Math.Max(0, 20 - PinnedCustomColors.Count);
        if (RecentCustomColors.Count > maxRecent)
        {
            RecentCustomColors.RemoveRange(maxRecent, RecentCustomColors.Count - maxRecent);
        }
    }

    public bool UseSourceBackgroundColors { get; set; } = true;
    public bool FadeBgColorWithVolume { get; set; } = true;
    public bool KeepOverlayOnWhileSettingsOpen { get; set; } = false;

    public string CarouselMode { get; set; } = "Full";
    public string CarouselMotionStyle { get; set; } = "3D Floating Pills";
    public string LastFullCarouselStyle { get; set; } = "3D Floating Pills";
    public string LastCompactCarouselStyle { get; set; } = "Top/Bottom Preview Morph";
    public string LastMinimalCarouselStyle { get; set; } = "Side Preview Morph";
    public bool InvertCarouselScroll { get; set; } = false;
    public string CardOrderDirection { get; set; } = "Ascending";
    public float CarouselVisibleNeighbors { get; set; } = 1.5f;
    public bool CarouselBlendColors { get; set; } = true;
    public bool EnableCarouselAnimation { get; set; } = true;
    public int CarouselOpenSpeed { get; set; } = 55;
    public int CarouselAnimationSpeed { get; set; } = 55;
    public bool CarouselBackgroundEnabled { get; set; } = true;
    public bool CompactShowNeighborPreviews { get; set; } = true;
    public string NeighborPreviewVisibility { get; set; } = "While Switching";

    public string OverlayPosition { get; set; } = "Bottom Center";
    public int PopupDurationMs { get; set; } = 2500;
    public int OverlayOpacity { get; set; } = 100;

    public int OverlayWidth { get; set; } = 360;
    public int OverlayHeight { get; set; } = 80;
    public bool EnableInterpolation { get; set; } = true;
    public int InterpolationSpeed { get; set; } = 45;
    public int StepSize { get; set; } = 10;
    public bool EnableEqualizationBuffer { get; set; } = true;

    public string OverlayIdentityMode { get; set; } = "Both";
    public string OverlayLevelMode { get; set; } = "Both";

    public int GetEffectiveCycleNextKey() => CycleNextKey != 0 ? CycleNextKey : QuickSwapKey;
    public string ActiveControlMode { get; set; } = "Volume";
    public int OverlayMaxFps { get; set; } = 0;

    public IEnumerable<AudioChannel> GetAllConfiguredPairs() =>
        (Collections != null && Collections.Count > 0)
            ? Collections.SelectMany(c => c.Channels)
            : CrossfadeCycleList;

    public AppSettings Clone()
    {
        return new AppSettings
        {
            Source1 = this.Source1,
            Source1Color = this.Source1Color,
            Source2 = this.Source2,
            Source2Color = this.Source2Color,
            Groups = this.Groups.Select(g => g.Clone()).ToList(),
            CrossfadeCycleList = this.CrossfadeCycleList.Select(c => c.Clone()).ToList(),
            RecentPrograms = new List<string>(this.RecentPrograms),
            KnownExecutablePaths = new Dictionary<string, string>(this.KnownExecutablePaths, StringComparer.OrdinalIgnoreCase),
            RunOnStartup = this.RunOnStartup,
            GlobalMuteMode = this.GlobalMuteMode,
            CrossfadeKeyUp = this.CrossfadeKeyUp,
            CrossfadeKeyMute = this.CrossfadeKeyMute,
            CrossfadeKeyDown = this.CrossfadeKeyDown,
            QuickSwapKey = this.QuickSwapKey,
            CycleNextKey = this.CycleNextKey,
            CyclePrevKey = this.CyclePrevKey,
            UnmutedColor = this.UnmutedColor,
            MutedColor = this.MutedColor,
            PinnedCustomColors = new List<string>(this.PinnedCustomColors),
            RecentCustomColors = new List<string>(this.RecentCustomColors),
            RecentCustomIcons = new List<string>(this.RecentCustomIcons),
            SavedCustomIcons = new List<string>(this.SavedCustomIcons),
            UseSourceBackgroundColors = this.UseSourceBackgroundColors,
            FadeBgColorWithVolume = this.FadeBgColorWithVolume,
            KeepOverlayOnWhileSettingsOpen = this.KeepOverlayOnWhileSettingsOpen,
            CarouselVisibleNeighbors = this.CarouselVisibleNeighbors,
            CarouselBlendColors = this.CarouselBlendColors,
            CarouselMotionStyle = this.CarouselMotionStyle,
            CarouselMode = this.CarouselMode,
            InvertCarouselScroll = this.InvertCarouselScroll,
            CardOrderDirection = this.CardOrderDirection,
            EnableCarouselAnimation = this.EnableCarouselAnimation,
            LastFullCarouselStyle = this.LastFullCarouselStyle,
            LastCompactCarouselStyle = this.LastCompactCarouselStyle,
            LastMinimalCarouselStyle = this.LastMinimalCarouselStyle,
            CarouselOpenSpeed = this.CarouselOpenSpeed,
            CarouselAnimationSpeed = this.CarouselAnimationSpeed,
            CarouselBackgroundEnabled = this.CarouselBackgroundEnabled,
            CompactShowNeighborPreviews = this.CompactShowNeighborPreviews,
            NeighborPreviewVisibility = this.NeighborPreviewVisibility,
            OverlayPosition = this.OverlayPosition,
            PopupDurationMs = this.PopupDurationMs,
            OverlayOpacity = this.OverlayOpacity,
            OverlayWidth = this.OverlayWidth,
            OverlayHeight = this.OverlayHeight,
            EnableInterpolation = this.EnableInterpolation,
            InterpolationSpeed = this.InterpolationSpeed,
            StepSize = this.StepSize,
            EnableEqualizationBuffer = this.EnableEqualizationBuffer,
            OverlayIdentityMode = this.OverlayIdentityMode,
            OverlayLevelMode = this.OverlayLevelMode,
            FollowActiveMonitor = this.FollowActiveMonitor,
            MonitorConfigs = this.MonitorConfigs.Select(m => m.Clone()).ToList(),
            ActiveControlMode = this.ActiveControlMode,
            Collections = this.Collections.Select(c => c.Clone()).ToList(),
            ActiveCollectionIndex = this.ActiveCollectionIndex,
            CarouselBackdropColor = this.CarouselBackdropColor,
            OverlayMaxFps = this.OverlayMaxFps,
            RememberVolumeOnStartup = this.RememberVolumeOnStartup,
            SavedPairPositions = new Dictionary<string, float>(this.SavedPairPositions, StringComparer.OrdinalIgnoreCase),
        };
    }

    public static string NormalizeExeName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string trimmed = raw.Trim();
        if (trimmed.StartsWith("Group: ", StringComparison.OrdinalIgnoreCase)) return trimmed;

        if (trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains(Path.AltDirectorySeparatorChar))
        {
            trimmed = Path.GetFileName(trimmed);
        }

        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? trimmed.ToLowerInvariant()
            : $"{trimmed.ToLowerInvariant()}.exe";
    }

    public static string NormalizeProcessKey(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string trimmed = NormalizeExeName(raw);
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 4);
        }
        return trimmed.Trim();
    }

    public void RecordProgramHistory(string? candidate, string? fullPath = null)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return;
        string trimmed = candidate.Trim();
        if (trimmed.StartsWith("Group: ", StringComparison.OrdinalIgnoreCase)) return;

        string normalized = NormalizeExeName(trimmed);
        if (string.IsNullOrEmpty(normalized)) return;

        if (!string.IsNullOrWhiteSpace(fullPath) && File.Exists(fullPath))
        {
            KnownExecutablePaths[normalized] = fullPath;
            AppIconCache.RegisterKnownPath(normalized, fullPath);
        }

        RecentPrograms.RemoveAll(p => p.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        RecentPrograms.Insert(0, normalized);

        if (RecentPrograms.Count > MaxHistoryCount)
        {
            RecentPrograms.RemoveRange(MaxHistoryCount, RecentPrograms.Count - MaxHistoryCount);
        }
    }

    public List<string> ResolveExecutables(string targetIdentifier)
    {
        List<string> results = new List<string>();
        if (string.IsNullOrWhiteSpace(targetIdentifier)) return results;

        if (targetIdentifier.StartsWith("Group: ", StringComparison.OrdinalIgnoreCase))
        {
            string groupName = targetIdentifier.Substring(7).Trim();
            var group = Groups.FirstOrDefault(g => g.GroupName.Equals(groupName, StringComparison.OrdinalIgnoreCase));
            if (group != null)
            {
                foreach (var exe in group.Executables)
                {
                    string norm = NormalizeExeName(exe);
                    if (!string.IsNullOrEmpty(norm)) results.Add(norm);
                }
            }
        }
        else
        {
            string norm = NormalizeExeName(targetIdentifier);
            if (!string.IsNullOrEmpty(norm)) results.Add(norm);
        }

        return results.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public List<string> GetOverlappingExecutables(string source1, string source2)
    {
        var list1 = ResolveExecutables(source1);
        var list2 = ResolveExecutables(source2);

        var set1Keys = new HashSet<string>(list1.Select(NormalizeProcessKey), StringComparer.OrdinalIgnoreCase);

        return list2
            .Where(exe => set1Keys.Contains(NormalizeProcessKey(exe)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}