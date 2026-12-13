using System.Diagnostics;
using System.IO;
using System.Text.Json;

static class Program
{
    private static Mutex? _mutex;

    [STAThread]
    static void Main()
    {
        Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);

        const string mutexName = "AudioCrossfader_SingleInstance_Mutex";
        _mutex = new Mutex(true, mutexName, out bool createdNew);

        if (!createdNew)
        {
            MessageBox.Show("Audio Crossfader is already running.", "Audio Crossfader", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => { };
        AppDomain.CurrentDomain.UnhandledException += (s, e) => { };

        try
        {
            Application.Run(new TrayApplicationContext());
        }
        finally
        {
            try { _mutex.ReleaseMutex(); } catch { }
        }
    }
}

public class TrayApplicationContext : ApplicationContext
{
    private NotifyIcon? _trayIcon;
    private readonly ContextMenuStrip _contextMenu;
    private AppSettings _activeSettings;
    private AudioCrossfaderWorker? _crossfaderWorker;
    private AudioCrossfader.Wpf.SettingsWindow? _settingsWindow;
    private readonly string _settingsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");

    public TrayApplicationContext()
    {
        if (System.Windows.Application.Current == null)
        {
            new System.Windows.Application
            {
                ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown
            };
        }

        _activeSettings = LoadSettings();
        AppIconCache.LoadPathsFromSettings(_activeSettings);

        _contextMenu = new ContextMenuStrip
        {
            Renderer = new DarkContextMenuRenderer(),
            BackColor = Color.FromArgb(32, 32, 32),
            ForeColor = Color.FromArgb(240, 240, 240),
            ShowImageMargin = true,
            Font = new Font("Segoe UI", 9f, FontStyle.Regular)
        };
        _contextMenu.Opening += (s, e) => PopulateTrayMenu();
        PopulateTrayMenu();

        Icon trayIconAsset = SystemIcons.Application;
        try
        {
            string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.ico");
            if (File.Exists(iconPath))
            {
                trayIconAsset = new Icon(iconPath);
            }
            else
            {
                trayIconAsset = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            }
        }
        catch { }

        _trayIcon = new NotifyIcon
        {
            Icon = trayIconAsset,
            ContextMenuStrip = _contextMenu,
            Visible = true,
            Text = "Audio Crossfader"
        };
        _trayIcon.DoubleClick += (s, e) => ShowSettings();

        StartWorker();
    }

    private AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                string json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                if (loaded.CycleNextKey == 0 && loaded.QuickSwapKey != 0)
                {
                    loaded.CycleNextKey = loaded.QuickSwapKey;
                }
                loaded.EnsureCollectionsInitialized();
                var firstCol = loaded.Collections.FirstOrDefault();
                if (firstCol != null)
                {
                    loaded.ApplyCollectionToActiveOverlayFields(firstCol);
                }
                loaded.RecordProgramHistory(loaded.Source1);
                loaded.RecordProgramHistory(loaded.Source2);
                return loaded;
            }
        }
        catch { }
        return new AppSettings();
    }

    public void SaveSettings(AppSettings newSettings)
    {
        _activeSettings = newSettings.Clone();
        PersistSettingsToDisk(_activeSettings);
        _crossfaderWorker?.UpdateSettings(_activeSettings, false);
        if (_settingsWindow != null && _settingsWindow.IsLoaded)
        {
            _crossfaderWorker?.SetSettingsWindowOpen(true, _activeSettings);
        }
    }

    public void TriggerOverlayPreview(AppSettings draftSettings, bool isColorPickerLive = false, bool visualOnly = false, bool animateTransition = true)
    {
        _crossfaderWorker?.PreviewOverlay(draftSettings, isColorPickerLive, visualOnly, animateTransition);
    }

    public void NotifySettingsWindowState(bool isOpen, AppSettings? draftSettings = null)
    {
        _crossfaderWorker?.SetSettingsWindowOpen(isOpen, draftSettings);
    }

    private void PersistSettingsToDisk(AppSettings settingsToSave)
    {
        try
        {
            string json = JsonSerializer.Serialize(settingsToSave, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsPath, json);
        }
        catch { }
    }

    private void StartWorker()
    {
        _crossfaderWorker = new AudioCrossfaderWorker(_activeSettings, mutatedSettings =>
        {
            _activeSettings = mutatedSettings;
            PersistSettingsToDisk(_activeSettings);

            var win = _settingsWindow;
            if (win != null && !win.Dispatcher.HasShutdownStarted)
            {
                win.Dispatcher.BeginInvoke(() =>
                {
                    if (win.IsLoaded)
                    {
                        win.SyncActiveSourcesFromCycle(mutatedSettings);
                    }
                });
            }
        });
        _crossfaderWorker.Start();
    }

    private void ShowSettings()
    {
        if (_settingsWindow == null || !_settingsWindow.IsLoaded)
        {
            _settingsWindow = new AudioCrossfader.Wpf.SettingsWindow(_activeSettings.Clone(), this);
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(_settingsWindow);
            _settingsWindow.Closed += (s, e) => NotifySettingsWindowState(false);
            _settingsWindow.Show();
            NotifySettingsWindowState(true, _activeSettings);
        }
        else if (_settingsWindow.WindowState == System.Windows.WindowState.Minimized)
        {
            _settingsWindow.WindowState = System.Windows.WindowState.Normal;
        }

        _settingsWindow.Topmost = true;
        _settingsWindow.Activate();
        _settingsWindow.Topmost = false;
        _settingsWindow.Focus();
    }

    private void PopulateTrayMenu()
    {
        _contextMenu.Items.Clear();
        _activeSettings.EnsureCollectionsInitialized();

        bool hasAnyChannels = false;
        bool useSubmenus = _activeSettings.Collections.Count > 1;

        for (int cIdx = 0; cIdx < _activeSettings.Collections.Count; cIdx++)
        {
            var col = _activeSettings.Collections[cIdx];
            var validChannels = col.Channels
                .Where(ch => !string.IsNullOrWhiteSpace(ch.Source1) && (ch.IsSingleMode || !string.IsNullOrWhiteSpace(ch.Source2)))
                .ToList();

            if (validChannels.Count == 0) continue;
            hasAnyChannels = true;

            string colName = string.IsNullOrWhiteSpace(col.Name) ? $"Collection {cIdx + 1}" : col.Name;

            if (useSubmenus)
            {
                var colMenu = new ToolStripMenuItem(colName);
                colMenu.DropDown.BackColor = Color.FromArgb(32, 32, 32);
                colMenu.DropDown.ForeColor = Color.FromArgb(240, 240, 240);
                colMenu.DropDown.Renderer = _contextMenu.Renderer;

                for (int pIdx = 0; pIdx < validChannels.Count; pIdx++)
                {
                    colMenu.DropDownItems.Add(CreateChannelMenuItem(cIdx, pIdx, validChannels[pIdx]));
                }
                _contextMenu.Items.Add(colMenu);
            }
            else
            {
                _contextMenu.Items.Add(new ToolStripMenuItem(colName) { Enabled = false });
                for (int pIdx = 0; pIdx < validChannels.Count; pIdx++)
                {
                    _contextMenu.Items.Add(CreateChannelMenuItem(cIdx, pIdx, validChannels[pIdx]));
                }
            }
        }

        if (!hasAnyChannels)
        {
            _contextMenu.Items.Add(new ToolStripMenuItem("No Channels Configured") { Enabled = false });
        }

        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add("Settings...", null, (s, e) => ShowSettings());
        _contextMenu.Items.Add("Exit", null, (s, e) => ExitApp());
    }

    private ToolStripMenuItem CreateChannelMenuItem(int colIndex, int channelIndex, AudioChannel ch)
    {
        string label = ch.IsSingleMode
            ? $"{AudioCrossfaderWorker.GetResolvedLabel(ch.Source1)} (Volume)"
            : $"{AudioCrossfaderWorker.GetResolvedLabel(ch.Source1)}  ⇄  {AudioCrossfaderWorker.GetResolvedLabel(ch.Source2)}";

        bool isActive = _activeSettings.ActiveCollectionIndex == colIndex &&
                        _activeSettings.Source1.Equals(ch.Source1, StringComparison.OrdinalIgnoreCase) &&
                        (ch.IsSingleMode || _activeSettings.Source2.Equals(ch.Source2, StringComparison.OrdinalIgnoreCase));

        var item = new ToolStripMenuItem(label) { Checked = isActive };
        item.Click += (s, e) => _crossfaderWorker?.SelectCollectionChannel(colIndex, channelIndex);
        return item;
    }

    private ToolStripMenuItem CreateChannelMenuItem(ChannelCollection col, AudioChannel ch)
    {
        string label = ch.IsSingleMode
            ? $"{AudioCrossfaderWorker.GetResolvedLabel(ch.Source1)} (Volume)"
            : $"{AudioCrossfaderWorker.GetResolvedLabel(ch.Source1)}  ⇄  {AudioCrossfaderWorker.GetResolvedLabel(ch.Source2)}";

        var item = new ToolStripMenuItem(label)
        {
            Checked = _activeSettings.Source1.Equals(ch.Source1, StringComparison.OrdinalIgnoreCase) &&
                      (ch.IsSingleMode || _activeSettings.Source2.Equals(ch.Source2, StringComparison.OrdinalIgnoreCase))
        };
        item.Click += (s, e) =>
        {
            var updated = _activeSettings.Clone();
            updated.ApplyCollectionToActiveOverlayFields(col, ch);
            SaveSettings(updated);
        };
        return item;
    }

    private void ExitApp()
    {
        _crossfaderWorker?.Stop();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        Application.Exit();
    }
}