using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace AirPlayServer;

public partial class MainWindow : Window
{
    private enum NavPage
    {
        Home,
        Diagnostics,
        History,
        Shortcuts,
        Stats,
        Settings,
        Video,
    }

    private const double PipLongEdge = 420;
    private const double PipMinLongEdge = 240;
    private const double PipEdgeMargin = 24;
    private const int ConnectVolume = 30;
    private const double PanelWidth = 292;
    private const double NavExpandedWidth = 236;
    private const double NavCollapsedWidth = 48;
    private static readonly TimeSpan ServerStartGrace = TimeSpan.FromSeconds(5);
    private static readonly Duration PanelSlideDuration = new(TimeSpan.FromMilliseconds(200));
    private static readonly TimeSpan SessionEndGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CoverArtTrackWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan EarlyDetailsWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RecentDropWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CleanFeedStartGrace = TimeSpan.FromSeconds(2);

    private const int VkEscape = 0x1B;

    private readonly Settings settings;
    private readonly DeviceHistoryStore deviceStore;
    private readonly ShortcutManager shortcutManager;
    private readonly string hostName;
    private readonly DispatcherTimer statsTimer;
    private readonly DispatcherTimer disconnectTimer;
    private readonly DispatcherTimer saveTimer;
    private readonly DispatcherTimer networkDebounceTimer;
    private readonly DispatcherTimer screenshotBannerTimer;
    private readonly DispatcherTimer deviceAdjustSavedTimer;
    private readonly Drawing.Icon? trayIcon = LoadTrayIcon();
    private readonly Forms.ContextMenuStrip trayMenu = new();
    private readonly Forms.ToolStripMenuItem trayPauseItem;
    private readonly Forms.NotifyIcon tray;
    private nint hwnd;
    private VideoHost? videoHost;
    private VideoHost? streamHost;
    private PinWindow? pinWindow;
    private ApStats lastStats;

    private NavPage currentPage = NavPage.Home;
    private NavPage pageBeforeStats = NavPage.Home;
    private bool navCollapsedOverride;

    private bool connected;
    private string connectedName = "";
    private string? currentDeviceKey;
    private bool sessionAutoFullscreen;
    private int sessionQualityPreset;
    private bool videoFrozen;
    private bool senderPaused;
    private bool streaming;
    private bool receptionPaused;
    private string trackTitle = "";
    private string trackArtist = "";
    private string trackAlbum = "";
    private DateTime trackInfoTime;
    private DateTime coverArtTime;
    private int coverArtVersion;
    private byte[]? queuedCoverArt;
    private bool decodingCoverArt;
    private AudioProgressState? audioProgress;
    private DateTime audioProgressTime;
    private bool disconnectNotice;
    private int serverState = Native.ServerStarting;
    private DateTime serverStartingSince = DateTime.UtcNow;
    private bool receiverReported;
    private int videoWidth;
    private int videoHeight;
    private int rotation;
    private bool videoReady;
    private bool sessionVideoSeen;
    private DateTime sessionEndRequested;
    private int volume;
    private ulong droppedFrames;
    private DateTime lastDropTime;
    private DateTime cleanFeedWaitingSince;
    private DiagnosticSnapshot diagnostics;
    private int diagnosticsCheckId;
    private int diagnosticsChecksRunning;
    private string? dismissedBannerKey;
    private string currentBannerKey = "";
    private string? lastScreenshotPath;
    private bool controlsPanelShown;
    private bool controlsForcedOpen;
    private bool fullscreen;
    private bool pip;
    private bool capturePrivacy;
    private bool captureExcluded;
    private bool captureExclusionFailed;
    private bool saveFailureReported;
    private bool quitting;
    private bool updatingControls = true;

    private WindowStyle savedStyle;
    private ResizeMode savedResizeMode;
    private WindowState savedState;
    private Rect savedBounds;
    private Win32.Rect savedNormalPosition;
    private double savedMinWidth;
    private double savedMinHeight;

    private Win32.Rect? preSessionRect;
    private double preSessionScale;
    private Win32.Rect fittedRect;
    private bool fitsUntouched;

    internal MainWindow(Settings settings, string hostName, DiagnosticSnapshot initialDiagnostics)
    {
        this.settings = settings;
        this.hostName = hostName;
        diagnostics = initialDiagnostics;
        deviceStore = DeviceHistoryStore.Load();
        shortcutManager = ShortcutManager.Load();
        sessionQualityPreset = settings.QualityPreset;
        sessionAutoFullscreen = settings.AutoFullscreenOnConnect;
        InitializeComponent();

        Title = AppBranding.AppName;
        PipTitleText.Text = AppBranding.AppName;
        Topmost = settings.AlwaysOnTop;

        statsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        statsTimer.Tick += (_, _) => RefreshStats();
        disconnectTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        disconnectTimer.Tick += (_, _) =>
        {
            disconnectTimer.Stop();
            disconnectNotice = false;
            UpdateHome();
        };
        saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        saveTimer.Tick += (_, _) =>
        {
            saveTimer.Stop();
            SaveSettings();
        };
        networkDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        networkDebounceTimer.Tick += (_, _) =>
        {
            networkDebounceTimer.Stop();
            CheckDiagnostics();
        };
        screenshotBannerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        screenshotBannerTimer.Tick += (_, _) =>
        {
            screenshotBannerTimer.Stop();
            ScreenshotBanner.Visibility = Visibility.Collapsed;
        };
        deviceAdjustSavedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        deviceAdjustSavedTimer.Tick += (_, _) =>
        {
            deviceAdjustSavedTimer.Stop();
            DeviceAdjustSavedText.Visibility = Visibility.Collapsed;
        };

        WirePageEvents();

        trayPauseItem = new Forms.ToolStripMenuItem("接続受付を一時停止") { CheckOnClick = false };
        trayPauseItem.Click += (_, _) => Dispatcher.BeginInvoke(() => SetReceptionPaused(!receptionPaused));
        tray = CreateTray();

        updateTimer.Tick += (_, _) => CheckForUpdates();
        IsVisibleChanged += (_, _) => OnShownOrHidden();
        StateChanged += (_, _) => OnShownOrHidden();
        Activated += (_, _) => QueueUpdatePrompt();
        Loaded += (_, _) =>
        {
            UpdateNavIndicator(animate: false);
            HomePageView.PlayEntranceAnimation();
        };

        NetworkChange.NetworkAddressChanged += OnSystemNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnSystemNetworkChanged;

        AlwaysOnTopToggle.IsChecked = settings.AlwaysOnTop;
        FreezeMuteAudioCheck.IsChecked = settings.FreezeMuteAudio;
        ScreenCastCheck.IsChecked = settings.ScreenCastEnabled;
        HideInterfaceCheck.IsChecked = settings.ScreenCastHideInterface;
        CropCheck.IsChecked = settings.ScreenCastCropToVideo;
        ScreenCastExpander.IsExpanded = settings.ScreenCastEnabled;
        ScreenCastOnBadge.Visibility = settings.ScreenCastEnabled ? Visibility.Visible : Visibility.Collapsed;
        QualityCombo.SelectedIndex = settings.QualityPreset;
        volume = StartVolume;
        ShowVolume();
        LoadVideoAdjustmentsIntoControls(
            settings.VideoFlipH, settings.VideoFlipV,
            settings.VideoBrightness, settings.VideoContrast, settings.VideoSaturation);
        updatingControls = false;

        ApplyNavRailLayout(animate: false);
        SyncSidebarKeyBadges();
        UpdateView();
    }

    internal bool IsQuitting => quitting;

    private double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private bool VideoShown => connected && videoReady && !streaming;

    private bool HasActiveMedia => VideoShown || streaming;

    private bool ControlsWanted => settings.ShowControls || controlsForcedOpen;

    private int StartVolume => Math.Min(settings.LocalVolume, ConnectVolume);

    private double MaxDialogHeight => Win32.GetWorkArea(hwnd).Height / DpiScale;

    private string DisplayConnectedName
    {
        get
        {
            DeviceRecord? rec = deviceStore.FindByKey(currentDeviceKey);
            if (rec != null)
            {
                return rec.DisplayName;
            }
            return connectedName;
        }
    }

    private void WirePageEvents()
    {
        HomePageView.OpenDiagnosticsRequested += () => NavigateTo(NavPage.Diagnostics);
        HomePageView.OpenHistoryRequested += () => NavigateTo(NavPage.History);
        HomePageView.ReceptionPauseToggled += SetReceptionPaused;
        HomePageView.RestartReceiverRequested += () =>
        {
            receptionPaused = false;
            UpdateTrayPauseMenu();
            Native.RestartReceiver();
            UpdateHome();
        };
        HomePageView.RestartBonjourRequested += RestartBonjourAsync;
        HomePageView.BannerActionRequested += HandleBannerActionAsync;
        HomePageView.DismissBannerRequested += () =>
        {
            dismissedBannerKey = currentBannerKey;
            UpdateHome();
        };
        HomePageView.IgnoreVpnRequested += IgnoreVpnAsync;
        HomePageView.EnablePinRequested += () =>
        {
            settings.RequirePin = true;
            ApplySettings();
            SettingsPageView.SyncFromSettings();
            UpdateHome();
        };
        HomePageView.RemoteCommandRequested += command =>
        {
            if (connected)
            {
                Native.RemoteCommand(command);
            }
        };
        HomePageView.VolumeChanged += SetVolume;
        HomePageView.DisconnectRequested += () => RequestDisconnect(fromWindowClose: false);

        HistoryPageView.Initialize(
            deviceStore,
            onDeviceChanged: OnDeviceRecordUpdated,
            onBlockListChanged: PushBlockedDevices);

        ShortcutsPageView.Initialize(shortcutManager, SyncSidebarKeyBadges);

        SettingsPageView.CheckRequested += () => CheckForUpdates(manual: true);
        SettingsPageView.UpdateOptionsChanged += UpdateOptionsChanged;
        SettingsPageView.OpenSetupWizardRequested += OpenSetupWizard;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // VideoHost の SDL2 HWND との干渉を避けるためタイトルバーのみ同期する。
        Win32.ApplyModernWindowFrame(
            new WindowInteropHelper(this).Handle, applyMica: false, forceDark: App.IsForcedDarkTheme);
    }

    internal unsafe bool StartReceiver()
    {
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd).AddHook(WndProc);

        ApCallbacks callbacks = NativeCallbacks.Create(this);
        ApConfig config = settings.ToConfig(hostName, volume);
        if (Native.Start(hwnd, &callbacks, &config) == 0)
        {
            return false;
        }

        PushBlockedDevices();
        PushVideoAdjustmentsFromControls();

        videoHost = new VideoHost(Native.GetView()) { Visibility = Visibility.Collapsed };
        VideoArea.Children.Add(videoHost);
        streamHost = new VideoHost(Native.GetStreamView()) { Visibility = Visibility.Collapsed };
        VideoArea.Children.Add(streamHost);

        DiagnosticsPageView.Initialize(
            diagnostics,
            settings,
            isStartupFlow: false,
            onSettingsChanged: () =>
            {
                ScheduleSave();
                SettingsPageView.SyncFromSettings();
            },
            onSnapshotUpdated: snapshot =>
            {
                diagnostics = snapshot;
                UpdateHome();
            },
            getReceptionPaused: () => receptionPaused,
            getHostName: () => hostName,
            getExtraSensitiveTokens: () => deviceStore.GetSensitiveTokens());

        SettingsPageView.Initialize(
            settings,
            hostName,
            hwnd,
            ApplySettings,
            () => NavigateTo(NavPage.Diagnostics),
            CheckDiagnostics,
            () => Quit());
        RefreshUpdateStatus();

        UpdateCaptureExclusion();
        UpdateStatsTimer();
        ScheduleUpdateCheck(TimeSpan.FromSeconds(10));
        return true;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (NavRail.Visibility == Visibility.Visible)
        {
            Dispatcher.BeginInvoke(() => UpdateNavIndicator(animate: false), DispatcherPriority.Loaded);
        }
    }

    private async void Window_Activated(object? sender, EventArgs e)
    {
        if (currentPage == NavPage.Diagnostics)
        {
            await DiagnosticsPageView.OnHostActivatedAsync();
        }
        if (!connected && diagnosticsChecksRunning == 0)
        {
            CheckDiagnostics();
        }
    }

    private void PushBlockedDevices()
    {
        if (videoHost != null || hwnd != 0)
        {
            Native.SetBlockedDevices(deviceStore.BuildNativeBlockListPayload());
        }
    }

    private void OnDeviceRecordUpdated(DeviceRecord device)
    {
        if (connected && !string.IsNullOrEmpty(currentDeviceKey) &&
            string.Equals(device.DeviceKey, currentDeviceKey, StringComparison.OrdinalIgnoreCase))
        {
            if (device.Blocked)
            {
                EndSession();
                return;
            }
            if (device.UseCustomVideoAdjustments)
            {
                LoadVideoAdjustmentsIntoControls(device.FlipH, device.FlipV, device.Brightness, device.Contrast, device.Saturation);
            }
            else
            {
                LoadVideoAdjustmentsIntoControls(settings.VideoFlipH, settings.VideoFlipV,
                    settings.VideoBrightness, settings.VideoContrast, settings.VideoSaturation);
            }
            PushVideoAdjustmentsFromControls();
            RefreshControls();
        }
        UpdateHome();
    }

    private void NavigateTo(NavPage page)
    {
        if (page == NavPage.Video && !HasActiveMedia)
        {
            page = NavPage.Home;
        }
        if (currentPage == page)
        {
            return;
        }
        if (currentPage == NavPage.Shortcuts)
        {
            ShortcutsPageView.CancelCapture();
        }
        if (currentPage == NavPage.Settings)
        {
            SettingsPageView.OnLeavingPage();
        }
        if (currentPage == NavPage.Stats)
        {
            StatsPageView.SetActive(false);
        }

        currentPage = page;
        if (page == NavPage.Diagnostics)
        {
            DiagnosticsPageView.ApplySnapshot(diagnostics);
        }
        else if (page == NavPage.Settings)
        {
            SettingsPageView.SyncFromSettings();
            RefreshUpdateStatus();
        }
        else if (page == NavPage.History)
        {
            HistoryPageView.Refresh(currentDeviceKey);
        }

        SyncNavRadioSelection();
        UpdateView();
        UpdateNavIndicator(animate: true);
        AnimateNavIconForPage(page);
        AnimateActivePageEntrance(page);
        StatsPageView.SetActive(page == NavPage.Stats);
        UpdateLoopAnimations();
    }

    private void AnimateNavIconForPage(NavPage page)
    {
        switch (page)
        {
            case NavPage.Home:
                UiAnimations.PopIcon(NavHomeIcon);
                break;
            case NavPage.Diagnostics:
                UiAnimations.PopIcon(NavDiagnosticsIcon);
                break;
            case NavPage.History:
                UiAnimations.SweepIcon(NavHistoryIcon);
                break;
            case NavPage.Shortcuts:
                UiAnimations.PopIcon(NavShortcutsIcon);
                break;
            case NavPage.Stats:
                UiAnimations.PopIcon(NavStatsIcon);
                break;
            case NavPage.Settings:
                UiAnimations.SpinIcon(NavSettingsIcon, 90, 280);
                break;
        }
    }

    private void AnimateActivePageEntrance(NavPage page)
    {
        UIElement? target = page switch
        {
            NavPage.Home => HomePageView,
            NavPage.Diagnostics => DiagnosticsPageView,
            NavPage.History => HistoryPageView,
            NavPage.Shortcuts => ShortcutsPageView,
            NavPage.Stats => StatsPageView,
            NavPage.Settings => SettingsPageView,
            _ => null,
        };
        if (target != null)
        {
            UiAnimations.AnimateSlideFadeIn(target, fromY: 8, ms: 185);
            if (page == NavPage.Home)
            {
                HomePageView.PlayEntranceAnimation();
            }
        }
    }

    private void NavSettings_MouseEnter(object sender, MouseEventArgs e)
    {
        UiAnimations.SpinIcon(NavSettingsIcon, 60, 260);
    }

    private void SyncNavRadioSelection()
    {
        NavHome.IsChecked = currentPage == NavPage.Home;
        NavDiagnostics.IsChecked = currentPage == NavPage.Diagnostics;
        NavHistory.IsChecked = currentPage == NavPage.History;
        NavShortcuts.IsChecked = currentPage == NavPage.Shortcuts;
        NavStats.IsChecked = currentPage == NavPage.Stats;
        NavSettings.IsChecked = currentPage == NavPage.Settings;
    }

    private void UpdateNavIndicator(bool animate)
    {
        RadioButton? selected = currentPage switch
        {
            NavPage.Home => NavHome,
            NavPage.Diagnostics => NavDiagnostics,
            NavPage.History => NavHistory,
            NavPage.Shortcuts => NavShortcuts,
            NavPage.Stats => NavStats,
            NavPage.Settings => NavSettings,
            _ => null,
        };
        if (selected == null || !selected.IsLoaded || NavRail.Visibility != Visibility.Visible)
        {
            NavActiveIndicator.Visibility = Visibility.Collapsed;
            return;
        }
        try
        {
            Point pt = selected.TranslatePoint(new Point(0, (selected.ActualHeight - NavActiveIndicator.Height) * 0.5), NavRailGrid);
            NavActiveIndicator.Visibility = Visibility.Visible;
            if (animate)
            {
                UiAnimations.AnimateIndicatorY(NavIndicatorTransform, pt.Y, 200);
            }
            else
            {
                NavIndicatorTransform.BeginAnimation(TranslateTransform.YProperty, null);
                NavIndicatorTransform.Y = pt.Y;
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void ApplyNavRailLayout(bool animate = true)
    {
        bool showRail = !fullscreen && !pip;
        NavRail.Visibility = showRail ? Visibility.Visible : Visibility.Collapsed;
        bool expanded = showRail && !navCollapsedOverride && settings.NavExpanded;
        double targetWidth = expanded ? NavExpandedWidth : NavCollapsedWidth;
        if (animate)
        {
            UiAnimations.AnimateWidth(NavRail, targetWidth, 190);
        }
        else
        {
            NavRail.BeginAnimation(FrameworkElement.WidthProperty, null);
            NavRail.Width = targetWidth;
        }

        TextBlock[] labels =
        [
            NavHomeLabel, NavDiagnosticsLabel, NavHistoryLabel,
            NavShortcutsLabel, NavStatsLabel, NavSettingsLabel, NavReturnLabel,
        ];
        foreach (TextBlock lbl in labels)
        {
            if (expanded)
            {
                lbl.Visibility = Visibility.Visible;
                if (animate)
                {
                    UiAnimations.AnimateOpacity(lbl, 1.0, 180);
                }
                else
                {
                    lbl.Opacity = 1.0;
                }
            }
            else if (animate)
            {
                UiAnimations.AnimateOpacity(lbl, 0.0, 100, () =>
                {
                    if (navCollapsedOverride || !settings.NavExpanded)
                    {
                        lbl.Visibility = Visibility.Collapsed;
                    }
                });
            }
            else
            {
                lbl.Opacity = 0.0;
                lbl.Visibility = Visibility.Collapsed;
            }
        }
        Dispatcher.BeginInvoke(() => UpdateNavIndicator(animate: animate), DispatcherPriority.Loaded);
    }

    private void UpdateLoopAnimations()
    {
        bool allowed = IsVisible &&
            WindowState != WindowState.Minimized &&
            currentPage == NavPage.Home &&
            !VideoShown &&
            !streaming;
        HomePageView.SetLoopAnimationsAllowed(allowed);
    }

    private void NavToggle_Click(object sender, RoutedEventArgs e)
    {
        if (currentPage == NavPage.Video && HasActiveMedia)
        {
            navCollapsedOverride = !navCollapsedOverride;
        }
        else
        {
            navCollapsedOverride = false;
            settings.NavExpanded = !settings.NavExpanded;
            ScheduleSave();
        }
        ApplyNavRailLayout(animate: true);
    }

    private void NavItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse(tag, out NavPage page))
        {
            NavigateTo(page);
        }
    }

    private void ReturnToVideo_Click(object sender, RoutedEventArgs e)
    {
        if (HasActiveMedia)
        {
            navCollapsedOverride = true;
            NavigateTo(NavPage.Video);
            ApplyNavRailLayout(animate: true);
        }
    }

    private void OpenShortcutsPage_Click(object sender, RoutedEventArgs e) => NavigateTo(NavPage.Shortcuts);

    private void SetReceptionPaused(bool paused)
    {
        if (receptionPaused == paused)
        {
            return;
        }
        receptionPaused = paused;
        Native.SetPaused(paused ? 1 : 0);
        UpdateTrayPauseMenu();
        UpdateHome();
    }

    private void UpdateTrayPauseMenu()
    {
        trayPauseItem.Checked = receptionPaused;
        trayPauseItem.Text = receptionPaused && connected
            ? "接続受付を一時停止（切断後に適用）"
            : "接続受付を一時停止";
    }

    private void OnSystemNetworkChanged(object? sender, EventArgs e)
    {
        if (quitting)
        {
            return;
        }
        Dispatcher.BeginInvoke(() =>
        {
            if (!quitting)
            {
                networkDebounceTimer.Stop();
                networkDebounceTimer.Start();
            }
        });
    }

    private async void CheckDiagnostics()
    {
        try
        {
            await RefreshDiagnosticsAsync();
        }
        catch (Exception e)
        {
            App.LogError("diagnostics", e);
        }
    }

    private async Task RefreshDiagnosticsAsync()
    {
        int id = ++diagnosticsCheckId;
        diagnosticsChecksRunning++;
        DiagnosticSnapshot snapshot;
        try
        {
            snapshot = await EnvironmentDiagnostics.RunAsync(
                Environment.ProcessPath, settings.IgnoredVpnAdapters);
        }
        finally
        {
            diagnosticsChecksRunning--;
        }
        if (id == diagnosticsCheckId && !quitting)
        {
            diagnostics = snapshot;
            DiagnosticsPageView.ApplySnapshot(snapshot);
            UpdateHome();
        }
    }

    internal void Quit(int exitCode = 0)
    {
        if (quitting)
        {
            return;
        }
        quitting = true;
        try
        {
            HomePageView.SetLoopAnimationsAllowed(false);
            SettingsPageView.OnLeavingPage();
            StatsPageView.SetActive(false);
            NetworkChange.NetworkAddressChanged -= OnSystemNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnSystemNetworkChanged;
            statsTimer.Stop();
            disconnectTimer.Stop();
            saveTimer.Stop();
            networkDebounceTimer.Stop();
            screenshotBannerTimer.Stop();
            deviceAdjustSavedTimer.Stop();
            updateTimer.Stop();
            updateWork?.Cancel();
            pinWindow?.Close();
            if (!settings.TrySave(out string error))
            {
                App.LogError("settings", error);
            }

            videoHost?.Dispose();
            streamHost?.Dispose();
            Native.Stop();
        }
        finally
        {
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
            trayIcon?.Dispose();
            Application.Current.Shutdown(exitCode);
        }
    }

    internal void OnConnectionChanged(bool isConnected, string deviceName)
    {
        if (quitting)
        {
            return;
        }
        bool changed = connected != isConnected;
        connected = isConnected;
        connectedName = deviceName;
        if (changed)
        {
            rotation = 0;
            videoReady = false;
            videoFrozen = false;
            senderPaused = false;
            sessionVideoSeen = false;
            lastDropTime = default;
            audioProgress = null;
            HomePageView.UpdateAudioProgress(null);
            HomePageView.UpdateAudioLevel(0);
            SyncFreezeUi();
            ScreenshotBanner.Visibility = Visibility.Collapsed;
        }
        if (changed && connected)
        {
            sessionAutoFullscreen = settings.AutoFullscreenOnConnect;
            sessionQualityPreset = settings.QualityPreset;
            disconnectTimer.Stop();
            disconnectNotice = false;
            DateTime now = DateTime.UtcNow;
            if (now - trackInfoTime > EarlyDetailsWindow)
            {
                SetTrack("", "", "");
            }
            if (now - coverArtTime > EarlyDetailsWindow)
            {
                ClearCoverArt();
            }
            InterruptUpdatePrompt();
            ShowFromTray();
        }
        else if (changed)
        {
            currentDeviceKey = null;
            sessionAutoFullscreen = settings.AutoFullscreenOnConnect;
            sessionQualityPreset = settings.QualityPreset;
            Native.SetVideoFrozen(0, settings.FreezeMuteAudio ? 1 : 0);
            LoadVideoAdjustmentsIntoControls(settings.VideoFlipH, settings.VideoFlipV,
                settings.VideoBrightness, settings.VideoContrast, settings.VideoSaturation);
            PushVideoAdjustmentsFromControls();

            SetPictureInPicture(false);
            SetCapturePrivacy(false);
            trackInfoTime = default;
            coverArtTime = default;
            SetTrack("", "", "");
            ClearCoverArt();
            if (!streaming)
            {
                LeaveSession();
                navCollapsedOverride = false;
                if (currentPage == NavPage.Video)
                {
                    NavigateTo(NavPage.Home);
                }
            }
            disconnectNotice = true;
            disconnectTimer.Stop();
            disconnectTimer.Start();
            CheckDiagnostics();
            QueueUpdatePrompt();
        }
        HistoryPageView.Refresh(currentDeviceKey);
        UpdateTrayPauseMenu();
        ApplyNavRailLayout(animate: true);
        UpdateView();
        UpdateLoopAnimations();
    }

    internal void OnDeviceInfoChanged(string deviceName, string deviceId, string model, string fingerprint, string remoteIp)
    {
        if (quitting || !connected)
        {
            return;
        }
        DeviceRecord record = deviceStore.RecordConnection(deviceName, deviceId, model, fingerprint, remoteIp);
        currentDeviceKey = record.DeviceKey;

        // ブロック済み端末が万一通過していた場合は即切断。
        if (record.Blocked)
        {
            PushBlockedDevices();
            EndSession();
            return;
        }

        // 端末別設定を適用。
        sessionAutoFullscreen = record.AutoFullscreen ?? settings.AutoFullscreenOnConnect;
        sessionQualityPreset = record.QualityPreset ?? settings.QualityPreset;
        updatingControls = true;
        QualityCombo.SelectedIndex = Math.Clamp(sessionQualityPreset, 0, 2);
        updatingControls = false;

        if (record.InitialRotation is int initRot)
        {
            rotation = initRot;
            Native.SetRotation(initRot);
        }
        if (record.InitialVolume is int initVol)
        {
            volume = Math.Clamp(initVol, 0, 100);
            ShowVolume();
        }
        if (record.UseCustomVideoAdjustments)
        {
            LoadVideoAdjustmentsIntoControls(record.FlipH, record.FlipV,
                record.Brightness, record.Contrast, record.Saturation);
        }
        else
        {
            LoadVideoAdjustmentsIntoControls(settings.VideoFlipH, settings.VideoFlipV,
                settings.VideoBrightness, settings.VideoContrast, settings.VideoSaturation);
        }
        PushVideoAdjustmentsFromControls();
        PushConfig();

        HistoryPageView.Refresh(currentDeviceKey);
        UpdateHome();
    }

    internal void OnAudioProgressChanged(uint start, uint curr, uint end)
    {
        if (quitting || !connected)
        {
            return;
        }
        AudioProgressState? parsed = AudioProgressHelper.TryParse(start, curr, end, lastStats.AudioStreamRate);
        audioProgress = parsed;
        audioProgressTime = DateTime.UtcNow;
        HomePageView.UpdateAudioProgress(parsed);
    }

    private void LeaveSession()
    {
        if (fullscreen)
        {
            ToggleFullscreen();
        }
        bool endedHere = DateTime.UtcNow - sessionEndRequested < SessionEndGrace;
        sessionEndRequested = default;
        if (settings.HideToTrayOnDisconnect && !endedHere)
        {
            Hide();
        }
        RestorePreSessionSize();
        volume = StartVolume;
        updatingControls = true;
        QualityCombo.SelectedIndex = settings.QualityPreset;
        updatingControls = false;
        ShowVolume();
        PushConfig();
    }

    internal void OnVideoStreamChanged(bool playing)
    {
        if (quitting || streaming == playing)
        {
            return;
        }
        if (playing)
        {
            SetPictureInPicture(false);
            streaming = true;
            disconnectTimer.Stop();
            disconnectNotice = false;
            InterruptUpdatePrompt();
            ShowFromTray();
            navCollapsedOverride = true;
            NavigateTo(NavPage.Video);
            if (settings.AutoFullscreenOnConnect && !fullscreen)
            {
                ToggleFullscreen();
            }
        }
        else
        {
            streaming = false;
            if (!connected)
            {
                LeaveSession();
                navCollapsedOverride = false;
                if (currentPage == NavPage.Video)
                {
                    NavigateTo(NavPage.Home);
                }
                QueueUpdatePrompt();
            }
        }
        ApplyNavRailLayout(animate: true);
        UpdateView();
        UpdateLoopAnimations();
    }

    internal void OnSenderPausedChanged(bool paused)
    {
        if (quitting || !connected || !paused || senderPaused)
        {
            return;
        }
        senderPaused = true;
        videoReady = false;
        if (currentPage == NavPage.Video)
        {
            NavigateTo(NavPage.Home);
        }
        UpdateView();
        UpdateLoopAnimations();
    }

    internal void OnVideoSizeChanged(int width, int height)
    {
        if (quitting || !connected)
        {
            return;
        }
        bool firstFrame = !sessionVideoSeen;
        bool sizeChanged = width != videoWidth || height != videoHeight;
        videoWidth = width;
        videoHeight = height;
        videoReady = true;
        senderPaused = false;
        sessionVideoSeen = true;

        if (streaming)
        {
            return;
        }
        if (firstFrame)
        {
            navCollapsedOverride = true;
            currentPage = NavPage.Video;
            SyncNavRadioSelection();
            ApplyNavRailLayout(animate: true);
        }
        if (firstFrame && sessionAutoFullscreen && !fullscreen)
        {
            ToggleFullscreen();
        }
        else if (pip)
        {
            if (sizeChanged)
            {
                ResizePipToAspect();
            }
        }
        else if ((firstFrame || sizeChanged) && !fullscreen && !settings.ScreenCastEnabled && currentPage == NavPage.Video)
        {
            FitWindowToVideo();
        }
        UpdateView();
        UpdateLoopAnimations();
    }

    internal void OnTrackInfoChanged(string title, string artist, string album)
    {
        if (quitting)
        {
            return;
        }
        trackInfoTime = DateTime.UtcNow;
        SetTrack(title, artist, album);
    }

    internal async void OnCoverArtChanged(byte[] image)
    {
        if (quitting)
        {
            return;
        }
        coverArtTime = DateTime.UtcNow;
        queuedCoverArt = image;
        if (decodingCoverArt)
        {
            return;
        }
        decodingCoverArt = true;
        try
        {
            while (queuedCoverArt is byte[] next)
            {
                queuedCoverArt = null;
                int version = coverArtVersion;
                BitmapSource? cover = await Task.Run(() => DecodeCoverArt(next));
                if (version == coverArtVersion && !quitting)
                {
                    HomePageView.SetCoverImage(cover);
                }
            }
        }
        catch (Exception e)
        {
            App.LogError("cover", e);
        }
        finally
        {
            decodingCoverArt = false;
        }
    }

    private static BitmapSource? DecodeCoverArt(byte[] image)
    {
        try
        {
            BitmapImage bitmap = new();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 320;
            bitmap.StreamSource = new MemoryStream(image);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void SetTrack(string title, string artist, string album)
    {
        bool trackChanged = title != trackTitle || artist != trackArtist || album != trackAlbum;
        if (trackChanged)
        {
            audioProgress = null;
            HomePageView.UpdateAudioProgress(null);
            if (DateTime.UtcNow - coverArtTime > CoverArtTrackWindow)
            {
                ClearCoverArt();
            }
        }
        trackTitle = title;
        trackArtist = artist;
        trackAlbum = album;
        string displayTitle = title.Length > 0 ? title : "不明なトラック";
        HomePageView.SetTrack(displayTitle, artist, album);
    }

    private void ClearCoverArt()
    {
        coverArtVersion++;
        queuedCoverArt = null;
        HomePageView.SetCoverImage(null);
    }

    internal void OnPinRequest(int generation, string remoteAddress, string pin)
    {
        if (quitting)
        {
            return;
        }
        pinWindow?.Close();
        InterruptUpdatePrompt();
        ShowFromTray();
        PinWindow window = new(generation, remoteAddress, pin, settings.HidePin) { Owner = this };
        window.Closed += (_, _) =>
        {
            if (pinWindow == window)
            {
                pinWindow = null;
                QueueUpdatePrompt();
            }
        };
        pinWindow = window;
        window.Show();
    }

    internal void OnPinClosed(int generation)
    {
        if (pinWindow != null && pinWindow.Generation == generation)
        {
            pinWindow.CloseRetired();
        }
    }

    private static bool IsTextInputFocused()
    {
        return Keyboard.FocusedElement switch
        {
            TextBoxBase => true,
            PasswordBox => true,
            ComboBox { IsEditable: true } => true,
            _ => false,
        };
    }

    private void SyncSidebarKeyBadges()
    {
        SetBadge(FreezeKeyBadge, FreezeKeyText, shortcutManager.Catalog.Get(ShortcutActionId.ToggleFreeze));
        SetBadge(RotateKeyBadge, RotateKeyText, shortcutManager.Catalog.Get(ShortcutActionId.Rotate));
        SetBadge(ResetViewKeyBadge, ResetViewKeyText, shortcutManager.Catalog.Get(ShortcutActionId.ResetView));
        SetBadge(FitVideoKeyBadge, FitVideoKeyText, shortcutManager.Catalog.Get(ShortcutActionId.FitVideo));
        SetBadge(PipKeyBadge, PipKeyText, shortcutManager.Catalog.Get(ShortcutActionId.TogglePip));
        SetBadge(FullscreenKeyBadge, FullscreenKeyText, shortcutManager.Catalog.Get(ShortcutActionId.ToggleFullscreen));
        SetBadge(AlwaysOnTopKeyBadge, AlwaysOnTopKeyText, shortcutManager.Catalog.Get(ShortcutActionId.ToggleAlwaysOnTop));
        SetBadge(PrivacyKeyBadge, PrivacyKeyText, shortcutManager.Catalog.Get(ShortcutActionId.TogglePrivacy));
        SetBadge(ScreenshotKeyBadge, ScreenshotKeyText, shortcutManager.Catalog.Get(ShortcutActionId.SaveScreenshot));
        SetBadge(DisconnectKeyBadge, DisconnectKeyText, shortcutManager.Catalog.Get(ShortcutActionId.Disconnect));
        SetBadge(FlipHKeyBadge, FlipHKeyText, shortcutManager.Catalog.Get(ShortcutActionId.ToggleFlipH));

        ShortcutChord statsChord = shortcutManager.Catalog.Get(ShortcutActionId.ToggleStats);
        NavStats.ToolTip = statsChord.IsEmpty ? "統計" : $"統計 ({statsChord.FormatDisplay()})";
    }

    private static void SetBadge(Border badge, TextBlock text, ShortcutChord chord)
    {
        if (chord.IsEmpty)
        {
            badge.Visibility = Visibility.Collapsed;
            text.Text = "";
        }
        else
        {
            text.Text = chord.FormatDisplay();
            badge.Visibility = Visibility.Visible;
        }
    }

    internal bool HandleShortcut(int virtualKey, bool ctrl, bool shift, bool alt)
    {
        if (quitting)
        {
            return false;
        }
        if (virtualKey == VkEscape && !ctrl && !alt && fullscreen)
        {
            ToggleFullscreen();
            return true;
        }
        if (!shortcutManager.Catalog.TryMatch(virtualKey, ctrl, shift, alt, out ShortcutActionId action))
        {
            return false;
        }

        switch (action)
        {
            case ShortcutActionId.ToggleSidebar:
                if (VideoShown && currentPage == NavPage.Video && !pip)
                {
                    SetShowControls(!ControlsWanted);
                    return true;
                }
                return false;
            case ShortcutActionId.ToggleFullscreen:
                ToggleFullscreen();
                return true;
            case ShortcutActionId.TogglePip:
                if (pip || VideoShown)
                {
                    SetPictureInPicture(!pip);
                    return true;
                }
                return false;
            case ShortcutActionId.ToggleAlwaysOnTop:
                settings.AlwaysOnTop = !settings.AlwaysOnTop;
                Topmost = pip || settings.AlwaysOnTop;
                AlwaysOnTopToggle.IsChecked = settings.AlwaysOnTop;
                ScheduleSave();
                return true;
            case ShortcutActionId.FitVideo:
                if (VideoShown)
                {
                    FitWindowToVideoExact();
                    return true;
                }
                return false;
            case ShortcutActionId.Rotate:
                if (VideoShown)
                {
                    Rotate();
                    return true;
                }
                return false;
            case ShortcutActionId.ResetView:
                if (VideoShown)
                {
                    Native.ResetView();
                    rotation = 0;
                    return true;
                }
                return false;
            case ShortcutActionId.ToggleFreeze:
                if (VideoShown)
                {
                    videoFrozen = !videoFrozen;
                    Native.SetVideoFrozen(videoFrozen ? 1 : 0, settings.FreezeMuteAudio ? 1 : 0);
                    SyncFreezeUi();
                    return true;
                }
                return false;
            case ShortcutActionId.ToggleFlipH:
                if (VideoShown)
                {
                    FlipHToggle.IsChecked = FlipHToggle.IsChecked != true;
                    PushVideoAdjustmentsFromControls();
                    SaveGlobalAdjustmentsIfNoDeviceOverride();
                    return true;
                }
                return false;
            case ShortcutActionId.TogglePrivacy:
                if (capturePrivacy || VideoShown)
                {
                    SetCapturePrivacy(!capturePrivacy);
                    return true;
                }
                return false;
            case ShortcutActionId.SaveScreenshot:
                if (VideoShown)
                {
                    _ = SaveScreenshotAsync();
                    return true;
                }
                return false;
            case ShortcutActionId.Disconnect:
                if (connected || streaming)
                {
                    RequestDisconnect(fromWindowClose: false);
                    return true;
                }
                return false;
            case ShortcutActionId.ToggleStats:
                if (!pip)
                {
                    if (currentPage == NavPage.Stats)
                    {
                        NavigateTo(HasActiveMedia ? NavPage.Video : pageBeforeStats);
                    }
                    else
                    {
                        pageBeforeStats = currentPage;
                        NavigateTo(NavPage.Stats);
                    }
                    return true;
                }
                return false;
            default:
                return false;
        }
    }

    internal void ToggleFullscreen()
    {
        if (quitting)
        {
            return;
        }
        if (pip)
        {
            SetPictureInPicture(false);
        }
        if (!fullscreen)
        {
            SaveWindowState();
            fullscreen = true;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            fullscreen = false;
            RestoreWindowState();
        }
        ApplyNavRailLayout(animate: false);
        UpdateView();
    }

    internal void ApplySettings()
    {
        Topmost = pip || settings.AlwaysOnTop;
        AlwaysOnTopToggle.IsChecked = settings.AlwaysOnTop;
        PushConfig();
        UpdateCaptureExclusion();
        ScheduleSave();
        UpdateView();
    }

    private unsafe void PushConfig()
    {
        int savedQuality = settings.QualityPreset;
        if (connected)
        {
            settings.QualityPreset = sessionQualityPreset;
        }
        ApConfig config = settings.ToConfig(hostName, volume);
        settings.QualityPreset = savedQuality;
        Native.SetConfig(&config);
    }

    private void ScheduleSave()
    {
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void SaveSettings()
    {
        if (settings.TrySave(out string error) || saveFailureReported)
        {
            return;
        }
        saveFailureReported = true;
        MessageBox.Show(this,
            $"設定を保存できなかったため、変更は {AppBranding.AppName} を閉じるまでのみ有効です。\n\n{error}",
            AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static Drawing.Icon? LoadTrayIcon()
    {
        if (Environment.ProcessPath is string path)
        {
            try
            {
                return Drawing.Icon.ExtractIcon(path, 0, Forms.SystemInformation.SmallIconSize.Width);
            }
            catch (Exception)
            {
            }
        }
        try
        {
            var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/iCasting.ico"));
            if (streamInfo != null)
            {
                using Stream stream = streamInfo.Stream;
                return new Drawing.Icon(stream);
            }
        }
        catch (Exception)
        {
        }
        return null;
    }

    private void OpenSetupWizard()
    {
        SetupWindow setup = new(diagnostics, settings, hostName, isStartupFlow: false, onSettingsChanged: () =>
        {
            SettingsPageView.SyncFromSettings();
            ApplySettings();
        })
        {
            Owner = this,
        };
        setup.ShowDialog();
        diagnostics = setup.LatestSnapshot;
        DiagnosticsPageView.ApplySnapshot(diagnostics);
        SettingsPageView.SyncFromSettings();
        ApplySettings();
        UpdateHome();
    }

    private Forms.NotifyIcon CreateTray()
    {
        trayMenu.Items.Add("ウィンドウを開く", null, (_, _) => ShowFromTray());
        trayMenu.Items.Add(trayPauseItem);
        trayMenu.Items.Add("環境チェック", null, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            ShowFromTray();
            NavigateTo(NavPage.Diagnostics);
        }));
        trayMenu.Items.Add("設定", null, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            ShowFromTray();
            NavigateTo(NavPage.Settings);
        }));
        trayMenu.Items.Add(new Forms.ToolStripSeparator());
        trayMenu.Items.Add("終了", null, (_, _) => Dispatcher.BeginInvoke(() => Quit()));

        Forms.NotifyIcon notifyIcon = new()
        {
            Icon = trayIcon ?? Drawing.SystemIcons.Application,
            Text = AppBranding.AppName,
            ContextMenuStrip = trayMenu,
            Visible = true,
        };
        notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ShowFromTray();
            }
        };
        return notifyIcon;
    }

    internal void ShowFromTray()
    {
        if (quitting)
        {
            return;
        }
        Show();
        if (WindowState == WindowState.Minimized)
        {
            Win32.ShowWindow(hwnd, Win32.SwRestore);
        }
        if (!Topmost)
        {
            Topmost = true;
            Topmost = pip || settings.AlwaysOnTop;
        }
        Activate();
    }

    private void OnShownOrHidden()
    {
        UpdateStatsTimer();
        UpdateLoopAnimations();
        QueueUpdatePrompt();
    }

    private void UpdateStatsTimer()
    {
        bool watch = videoHost != null && !quitting && IsVisible && WindowState != WindowState.Minimized;
        if (watch == statsTimer.IsEnabled)
        {
            return;
        }
        if (watch)
        {
            RefreshStats();
            statsTimer.Start();
        }
        else
        {
            statsTimer.Stop();
        }
    }

    private void UpdateView(bool animatePanel = false)
    {
        bool showVideoSurface = HasActiveMedia && currentPage == NavPage.Video;
        bool showMirrorVideo = VideoShown && currentPage == NavPage.Video;
        bool showStreamVideo = streaming && currentPage == NavPage.Video;

        VideoArea.Visibility = showVideoSurface ? Visibility.Visible : Visibility.Collapsed;
        if (videoHost != null)
        {
            videoHost.Visibility = showMirrorVideo ? Visibility.Visible : Visibility.Collapsed;
        }
        if (streamHost != null)
        {
            streamHost.Visibility = showStreamVideo ? Visibility.Visible : Visibility.Collapsed;
        }
        StreamBar.Visibility = showStreamVideo && !fullscreen ? Visibility.Visible : Visibility.Collapsed;

        PagesHost.Visibility = showVideoSurface ? Visibility.Collapsed : Visibility.Visible;
        ActiveSessionBanner.Visibility = HasActiveMedia && currentPage != NavPage.Video
            ? Visibility.Visible : Visibility.Collapsed;
        if (ActiveSessionBanner.Visibility == Visibility.Visible)
        {
            string display = DisplayConnectedName;
            string label = display.Length > 0 ? $"「{display}」" : "AirPlay";
            ActiveSessionBannerText.Text = $"{label} のミラーリングを継続中（ページ切替中も通信は維持されます）";
        }
        ReturnToVideoNavButton.Visibility = HasActiveMedia && currentPage != NavPage.Video && !fullscreen && !pip
            ? Visibility.Visible : Visibility.Collapsed;

        HomePageView.Visibility = currentPage == NavPage.Home ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsPageView.Visibility = currentPage == NavPage.Diagnostics ? Visibility.Visible : Visibility.Collapsed;
        HistoryPageView.Visibility = currentPage == NavPage.History ? Visibility.Visible : Visibility.Collapsed;
        ShortcutsPageView.Visibility = currentPage == NavPage.Shortcuts ? Visibility.Visible : Visibility.Collapsed;
        StatsPageView.Visibility = currentPage == NavPage.Stats ? Visibility.Visible : Visibility.Collapsed;
        SettingsPageView.Visibility = currentPage == NavPage.Settings ? Visibility.Visible : Visibility.Collapsed;

        SetControlsPanel(showMirrorVideo && ControlsWanted && !pip, animatePanel);
        ShowControlsStrip.Visibility = showMirrorVideo && !ControlsWanted && !pip && !fullscreen
            ? Visibility.Visible : Visibility.Collapsed;
        PipBar.Visibility = pip ? Visibility.Visible : Visibility.Collapsed;
        UpdateHome();
        RefreshControls();
    }

    private void SetControlsPanel(bool show, bool animate)
    {
        if (show == controlsPanelShown)
        {
            return;
        }
        controlsPanelShown = show;
        if (!animate || !UiAnimations.Enabled)
        {
            ControlsPanel.BeginAnimation(WidthProperty, null);
            ControlsPanel.Width = PanelWidth;
            ControlsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        DoubleAnimation slide = new(show ? PanelWidth : 0, PanelSlideDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        if (show && ControlsPanel.Visibility != Visibility.Visible)
        {
            slide.From = 0;
        }
        else if (!show)
        {
            slide.Completed += (_, _) =>
            {
                if (!controlsPanelShown)
                {
                    ControlsPanel.Visibility = Visibility.Collapsed;
                }
            };
        }
        ControlsPanel.Visibility = Visibility.Visible;
        ControlsPanel.BeginAnimation(WidthProperty, slide);
    }

    private void UpdateHome()
    {
        bool running = serverState == Native.ServerRunning;
        bool isPaused = receptionPaused || serverState == Native.ServerPaused;
        bool starting = !isPaused && serverState == Native.ServerStarting &&
            DateTime.UtcNow - serverStartingSince < ServerStartGrace;
        bool unavailable = !running && !starting && !isPaused;
        int error = serverState == Native.ServerStarting ? Native.ServerErrorBonjour : lastStats.ServerError;
        string receiverName = settings.ReceiverName(hostName);

        HomePageView.UpdateState(
            receiverName,
            diagnostics,
            settings,
            lastStats,
            serverState,
            starting,
            unavailable,
            error,
            connected,
            DisplayConnectedName,
            senderPaused,
            disconnectNotice,
            receptionPaused,
            volume,
            deviceStore.GetAllSortedByRecent(),
            dismissedBannerKey,
            out currentBannerKey);

        if (unavailable && error == Native.ServerErrorBonjour)
        {
            NavDiagnosticsDot.SetResourceReference(Shape.FillProperty, "SystemFillColorCriticalBrush");
            NavDiagnosticsDot.Visibility = Visibility.Visible;
        }
        else if (diagnostics.HasUrgentIssue)
        {
            NavDiagnosticsDot.SetResourceReference(Shape.FillProperty, "SystemFillColorCautionBrush");
            NavDiagnosticsDot.Visibility = Visibility.Visible;
        }
        else if (diagnostics.IsPublicInfoOnly)
        {
            NavDiagnosticsDot.SetResourceReference(Shape.FillProperty, "AccentFillColorDefaultBrush");
            NavDiagnosticsDot.Visibility = Visibility.Visible;
        }
        else
        {
            NavDiagnosticsDot.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshStats()
    {
        lastStats = Native.GetStats();
        if (lastStats.DroppedFrames > droppedFrames)
        {
            lastDropTime = DateTime.UtcNow;
        }
        droppedFrames = lastStats.DroppedFrames;

        receiverReported |= lastStats.ServerState != Native.ServerOffline ||
            lastStats.ServerError != Native.ServerErrorNone ||
            DateTime.UtcNow - serverStartingSince >= ServerStartGrace;
        int state = receiverReported ? lastStats.ServerState : serverState;
        if (state != serverState)
        {
            serverState = state;
            if (serverState == Native.ServerStarting)
            {
                serverStartingSince = DateTime.UtcNow;
            }
            UpdateHome();
        }
        else if (serverState != Native.ServerRunning || (connected && !videoReady))
        {
            UpdateHome();
        }

        // 音楽プレイヤーの入力レベルメータと経過時間の滑らか更新
        if (connected && lastStats.AudioStreamRate > 0)
        {
            HomePageView.UpdateAudioLevel(lastStats.InputLevel);
            if (audioProgress is AudioProgressState baseProg && lastStats.InputLevel > 0.002f)
            {
                double deltaSec = (DateTime.UtcNow - audioProgressTime).TotalSeconds;
                double elapsed = Math.Clamp(baseProg.ElapsedSeconds + deltaSec, 0.0, baseProg.DurationSeconds);
                double ratio = baseProg.DurationSeconds > 0 ? Math.Clamp(elapsed / baseProg.DurationSeconds, 0.0, 1.0) : 0.0;
                HomePageView.UpdateAudioProgress(new AudioProgressState(elapsed, baseProg.DurationSeconds, ratio));
            }
        }

        if (ControlsPanel.Visibility == Visibility.Visible)
        {
            RefreshControls();
        }
    }

    private void RefreshControls()
    {
        ApStats stats = lastStats;
        DateTime now = DateTime.UtcNow;

        string sender = DisplayConnectedName.Length > 0 ? DisplayConnectedName : "AirPlay セッション";
        SessionText.Text = sender;
        SessionText.ToolTip = $"送信元: {sender}\n受信機: {settings.ReceiverName(hostName)}";

        string resolution = stats.VideoWidth > 0 && stats.VideoHeight > 0
            ? $"{stats.VideoWidth} × {stats.VideoHeight}" : "--";
        string fps = stats.DisplayFps > 0 ? $"{stats.DisplayFps:0.0} fps" : "-- fps";
        string bitrate = stats.BitrateMbps > 0 ? $"{stats.BitrateMbps:0.0} Mbps" : "-- Mbps";
        StatsText.Text = $"{resolution} · {fps} · {bitrate}";

        DroppedText.Text = $"フレームドロップ: {stats.DroppedFrames} / {stats.TotalFrames}";
        DroppedText.Visibility = now - lastDropTime < RecentDropWindow ? Visibility.Visible : Visibility.Collapsed;

        ViewText.Text = $"{stats.Zoom:0.0}× / {stats.Rotation}°";
        ResetViewButton.IsEnabled = stats.Zoom > 1.0001f || stats.Rotation != 0;
        PrivacyToggle.IsChecked = capturePrivacy;
        AlwaysOnTopToggle.IsChecked = settings.AlwaysOnTop;
        ExclusionWarning.Visibility = captureExclusionFailed ? Visibility.Visible : Visibility.Collapsed;

        ScreenCastOptions.Visibility = settings.ScreenCastEnabled ? Visibility.Visible : Visibility.Collapsed;
        ScreenCastOnBadge.Visibility = settings.ScreenCastEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (!controlsPanelShown || !settings.ScreenCastEnabled || stats.CleanFeedReady != 0)
        {
            cleanFeedWaitingSince = default;
        }
        else if (cleanFeedWaitingSince == default)
        {
            cleanFeedWaitingSince = now;
        }
        CleanFeedWaitingText.Visibility =
            cleanFeedWaitingSince != default && now - cleanFeedWaitingSince > CleanFeedStartGrace
            ? Visibility.Visible : Visibility.Collapsed;
        CaptureProtectionText.Visibility = settings.ScreenCastHideInterface && captureExclusionFailed
            ? Visibility.Visible : Visibility.Collapsed;

        AudioText.Text = $"端末音量 {Percent(stats.SenderVolume)}% · 入力レベル {Percent(stats.InputLevel)}%";
        VolumeText.Text = $"{volume}%";
        SaveDeviceAdjustButton.IsEnabled = connected && !string.IsNullOrEmpty(currentDeviceKey);
    }

    internal static int Percent(float value) => (int)(Math.Clamp(value, 0f, 1f) * 100f + 0.5f);

    private void SyncFreezeUi()
    {
        FreezeToggle.IsChecked = videoFrozen;
        FreezeStatusBadge.Visibility = videoFrozen ? Visibility.Visible : Visibility.Collapsed;
        FreezeIcon.Text = videoFrozen ? "\uE768" : "\uE769";
        FreezeButtonText.Text = videoFrozen ? "映像を再開" : "映像を一時停止";
        FreezeMuteAudioCheck.IsChecked = settings.FreezeMuteAudio;
    }

    private void Freeze_Click(object sender, RoutedEventArgs e)
    {
        if (!VideoShown)
        {
            FreezeToggle.IsChecked = false;
            return;
        }
        videoFrozen = FreezeToggle.IsChecked == true;
        Native.SetVideoFrozen(videoFrozen ? 1 : 0, settings.FreezeMuteAudio ? 1 : 0);
        SyncFreezeUi();
    }

    private void FreezeMuteAudio_Click(object sender, RoutedEventArgs e)
    {
        settings.FreezeMuteAudio = FreezeMuteAudioCheck.IsChecked == true;
        if (videoFrozen)
        {
            Native.SetVideoFrozen(1, settings.FreezeMuteAudio ? 1 : 0);
        }
        ScheduleSave();
    }

    private void LoadVideoAdjustmentsIntoControls(bool flipH, bool flipV, double brightness, double contrast, double saturation)
    {
        bool prev = updatingControls;
        updatingControls = true;
        FlipHToggle.IsChecked = flipH;
        FlipVToggle.IsChecked = flipV;
        BrightnessSlider.Value = Math.Clamp(Math.Round(brightness * 100.0), -100, 100);
        ContrastSlider.Value = Math.Clamp(Math.Round(contrast * 100.0), 20, 200);
        SaturationSlider.Value = Math.Clamp(Math.Round(saturation * 100.0), 0, 200);
        UpdateVideoAdjustLabels();
        updatingControls = prev;
    }

    private void UpdateVideoAdjustLabels()
    {
        int b = (int)Math.Round(BrightnessSlider.Value);
        int c = (int)Math.Round(ContrastSlider.Value);
        int s = (int)Math.Round(SaturationSlider.Value);
        BrightnessValueText.Text = $"{b:+0;-0;0}%";
        ContrastValueText.Text = $"{c}%";
        SaturationValueText.Text = $"{s}%";
        bool modified = FlipHToggle.IsChecked == true || FlipVToggle.IsChecked == true ||
            b != 0 || c != 100 || s != 100;
        VideoAdjustActiveBadge.Visibility = modified ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PushVideoAdjustmentsFromControls()
    {
        bool flipH = FlipHToggle.IsChecked == true;
        bool flipV = FlipVToggle.IsChecked == true;
        float brightness = (float)(BrightnessSlider.Value / 100.0);
        float contrast = (float)(ContrastSlider.Value / 100.0);
        float saturation = (float)(SaturationSlider.Value / 100.0);
        UpdateVideoAdjustLabels();
        Native.SetVideoAdjustments(flipH ? 1 : 0, flipV ? 1 : 0, brightness, contrast, saturation);
    }

    private void VideoAdjust_Changed(object sender, RoutedEventArgs e)
    {
        if (updatingControls)
        {
            return;
        }
        PushVideoAdjustmentsFromControls();
        SaveGlobalAdjustmentsIfNoDeviceOverride();
    }

    private void VideoAdjustSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingControls)
        {
            return;
        }
        PushVideoAdjustmentsFromControls();
        SaveGlobalAdjustmentsIfNoDeviceOverride();
    }

    private void SaveGlobalAdjustmentsIfNoDeviceOverride()
    {
        DeviceRecord? current = connected ? deviceStore.FindByKey(currentDeviceKey) : null;
        if (current is { UseCustomVideoAdjustments: true })
        {
            return;
        }
        settings.VideoFlipH = FlipHToggle.IsChecked == true;
        settings.VideoFlipV = FlipVToggle.IsChecked == true;
        settings.VideoBrightness = BrightnessSlider.Value / 100.0;
        settings.VideoContrast = ContrastSlider.Value / 100.0;
        settings.VideoSaturation = SaturationSlider.Value / 100.0;
        ScheduleSave();
    }

    private void ResetVideoAdjust_Click(object sender, RoutedEventArgs e)
    {
        LoadVideoAdjustmentsIntoControls(false, false, 0.0, 1.0, 1.0);
        PushVideoAdjustmentsFromControls();
        SaveGlobalAdjustmentsIfNoDeviceOverride();
    }

    private void SaveDeviceAdjust_Click(object sender, RoutedEventArgs e)
    {
        DeviceRecord? current = deviceStore.FindByKey(currentDeviceKey);
        if (current == null)
        {
            return;
        }
        current.UseCustomVideoAdjustments = true;
        current.FlipH = FlipHToggle.IsChecked == true;
        current.FlipV = FlipVToggle.IsChecked == true;
        current.Brightness = BrightnessSlider.Value / 100.0;
        current.Contrast = ContrastSlider.Value / 100.0;
        current.Saturation = SaturationSlider.Value / 100.0;
        deviceStore.Save();
        DeviceAdjustSavedText.Text = $"{current.DisplayName} 専用として保存しました ✓";
        DeviceAdjustSavedText.Visibility = Visibility.Visible;
        deviceAdjustSavedTimer.Stop();
        deviceAdjustSavedTimer.Start();
        HistoryPageView.Refresh(currentDeviceKey);
    }

    private void PresetIphonePortrait_Click(object sender, RoutedEventArgs e) => ApplyWindowAspectPreset(9.0, 19.5);
    private void PresetIpadLandscape_Click(object sender, RoutedEventArgs e) => ApplyWindowAspectPreset(4.0, 3.0);
    private void Preset16x9_Click(object sender, RoutedEventArgs e) => ApplyWindowAspectPreset(16.0, 9.0);
    private void Preset1To1_Click(object sender, RoutedEventArgs e) => ApplyWindow1To1Preset();

    private void ApplyWindowAspectPreset(double aspectW, double aspectH)
    {
        if (fullscreen) ToggleFullscreen();
        if (pip) SetPictureInPicture(false);
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;

        double scale = DpiScale;
        Win32.Rect work = Win32.GetWorkArea(hwnd);
        Win32.Rect window = Win32.GetWindowRect(hwnd);
        Win32.Rect client = Win32.GetClientRect(hwnd);
        double sideWidth = (ControlsWanted ? PanelWidth : ShowControlsStrip.Width) +
            (NavRail.Visibility == Visibility.Visible ? NavRail.Width : 0);
        int chromeWidth = window.Width - client.Width + (int)Math.Round(sideWidth * scale);
        int chromeHeight = window.Height - client.Height;

        int maxVideoW = Math.Max(1, work.Width - chromeWidth);
        int maxVideoH = Math.Max(1, work.Height - chromeHeight);
        int targetH = Math.Clamp((int)Math.Round(work.Height * 0.78) - chromeHeight, 240, maxVideoH);
        int targetW = (int)Math.Round(targetH * aspectW / aspectH);
        if (targetW > maxVideoW)
        {
            targetW = maxVideoW;
            targetH = (int)Math.Round(targetW * aspectH / aspectW);
        }

        int outerW = Math.Clamp(targetW + chromeWidth, Math.Min((int)Math.Round(MinWidth * scale), work.Width), work.Width);
        int outerH = Math.Clamp(targetH + chromeHeight, Math.Min((int)Math.Round(MinHeight * scale), work.Height), work.Height);
        int x = Math.Clamp((window.Left + window.Right - outerW) / 2, work.Left, work.Right - outerW);
        int y = Math.Clamp((window.Top + window.Bottom - outerH) / 2, work.Top, work.Bottom - outerH);
        Win32.SetWindowPos(hwnd, 0, x, y, outerW, outerH, Win32.SwpNoZOrder | Win32.SwpNoActivate);
    }

    private void ApplyWindow1To1Preset()
    {
        if (videoWidth <= 0 || videoHeight <= 0)
        {
            return;
        }
        if (fullscreen) ToggleFullscreen();
        if (pip) SetPictureInPicture(false);
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;

        double scale = DpiScale;
        Win32.Rect work = Win32.GetWorkArea(hwnd);
        Win32.Rect window = Win32.GetWindowRect(hwnd);
        Win32.Rect client = Win32.GetClientRect(hwnd);
        double sideWidth = (ControlsWanted ? PanelWidth : ShowControlsStrip.Width) +
            (NavRail.Visibility == Visibility.Visible ? NavRail.Width : 0);
        int chromeWidth = window.Width - client.Width + (int)Math.Round(sideWidth * scale);
        int chromeHeight = window.Height - client.Height;
        (int shownW, int shownH) = rotation is 90 or 270 ? (videoHeight, videoWidth) : (videoWidth, videoHeight);

        int maxVideoW = Math.Max(1, work.Width - chromeWidth);
        int maxVideoH = Math.Max(1, work.Height - chromeHeight);
        double fit = Math.Min(1.0, Math.Min((double)maxVideoW / shownW, (double)maxVideoH / shownH));
        int targetW = (int)Math.Round(shownW * fit);
        int targetH = (int)Math.Round(shownH * fit);
        int outerW = Math.Clamp(targetW + chromeWidth, Math.Min((int)Math.Round(MinWidth * scale), work.Width), work.Width);
        int outerH = Math.Clamp(targetH + chromeHeight, Math.Min((int)Math.Round(MinHeight * scale), work.Height), work.Height);
        int x = Math.Clamp((window.Left + window.Right - outerW) / 2, work.Left, work.Right - outerW);
        int y = Math.Clamp((window.Top + window.Bottom - outerH) / 2, work.Top, work.Bottom - outerH);
        Win32.SetWindowPos(hwnd, 0, x, y, outerW, outerH, Win32.SwpNoZOrder | Win32.SwpNoActivate);
    }

    private void ShowVolume()
    {
        bool wasUpdating = updatingControls;
        updatingControls = true;
        VolumeSlider.Value = volume;
        StreamVolumeSlider.Value = volume;
        HomePageView.SetVolume(volume);
        updatingControls = wasUpdating;
        VolumeText.Text = StreamVolumeText.Text = $"{volume}%";
    }

    private void SetVolume(int newVolume)
    {
        volume = Math.Clamp(newVolume, 0, 100);
        settings.LocalVolume = volume;
        ShowVolume();
        ApplySettings();
    }

    private void SetShowControls(bool show)
    {
        controlsForcedOpen = false;
        settings.ShowControls = show;
        ScheduleSave();
        UpdateView(animatePanel: true);
    }

    private void Rotate()
    {
        rotation = Native.Rotate();
        if (pip)
        {
            ResizePipToAspect();
        }
    }

    private void SetCapturePrivacy(bool enabled)
    {
        if ((enabled && !connected) || capturePrivacy == enabled)
        {
            return;
        }
        capturePrivacy = enabled;
        if (!UpdateCaptureExclusion() && enabled)
        {
            capturePrivacy = false;
            UpdateCaptureExclusion();
            RefreshControls();
            return;
        }
        Native.SetCapturePrivacy(enabled ? 1 : 0);
        controlsForcedOpen = enabled;
        UpdateView(animatePanel: true);
    }

    private bool UpdateCaptureExclusion()
    {
        bool exclude = capturePrivacy || (settings.ScreenCastEnabled && settings.ScreenCastHideInterface);
        if (exclude == captureExcluded)
        {
            return !exclude || !captureExclusionFailed;
        }
        if (Win32.SetWindowDisplayAffinity(hwnd, exclude ? Win32.WdaExcludeFromCapture : Win32.WdaNone))
        {
            captureExcluded = exclude;
            captureExclusionFailed = false;
            return true;
        }
        if (exclude)
        {
            captureExclusionFailed = true;
        }
        return false;
    }

    private void SaveWindowState()
    {
        savedStyle = WindowStyle;
        savedResizeMode = ResizeMode;
        savedState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        savedBounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        savedNormalPosition = Win32.GetNormalPosition(hwnd);
        savedMinWidth = MinWidth;
        savedMinHeight = MinHeight;
    }

    private void RestoreWindowState()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowStyle = savedStyle;
            ResizeMode = savedResizeMode;
            MinWidth = savedMinWidth;
            MinHeight = savedMinHeight;
            Win32.SetMinimizedRestore(hwnd, savedNormalPosition, savedState == WindowState.Maximized);
            return;
        }
        WindowState = WindowState.Normal;
        WindowStyle = savedStyle;
        ResizeMode = savedResizeMode;
        MinWidth = savedMinWidth;
        MinHeight = savedMinHeight;
        Left = savedBounds.Left;
        Top = savedBounds.Top;
        Width = savedBounds.Width;
        Height = savedBounds.Height;
        Win32.KeepOnDesktop(hwnd);
        WindowState = savedState;
    }

    private void SetPictureInPicture(bool enabled)
    {
        if (pip == enabled || (enabled && !VideoShown))
        {
            return;
        }
        if (enabled)
        {
            if (fullscreen)
            {
                ToggleFullscreen();
            }
            SaveWindowState();
            pip = true;
            currentPage = NavPage.Video;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 0;
            MinHeight = 0;
            Topmost = true;
            Title = $"{AppBranding.AppName} - ピクチャー イン ピクチャー";
            ApplyNavRailLayout(animate: false);
            UpdateView();
            SizePip(PipLongEdge, true);
        }
        else
        {
            pip = false;
            Topmost = settings.AlwaysOnTop;
            Title = AppBranding.AppName;
            RestoreWindowState();
            ApplyNavRailLayout(animate: false);
            UpdateView();
        }
    }

    private double PipAspect()
    {
        int width = videoWidth > 0 ? videoWidth : 16;
        int height = videoHeight > 0 ? videoHeight : 9;
        if (rotation == 90 || rotation == 270)
        {
            (width, height) = (height, width);
        }
        return (double)width / height;
    }

    private void SizePip(double longEdge, bool placeBottomRight)
    {
        double aspect = PipAspect();
        double scale = DpiScale;
        double videoWidthDips = aspect >= 1 ? longEdge : longEdge * aspect;
        double videoHeightDips = aspect >= 1 ? longEdge / aspect : longEdge;
        Win32.Rect window = Win32.GetWindowRect(hwnd);
        Win32.Rect client = Win32.GetClientRect(hwnd);
        int outerWidth = (int)Math.Round(videoWidthDips * scale) + window.Width - client.Width;
        int outerHeight = (int)Math.Round((videoHeightDips + PipBar.Height) * scale) + window.Height - client.Height;

        int x;
        int y;
        if (placeBottomRight)
        {
            Win32.Rect work = Win32.GetWorkArea(hwnd);
            int margin = (int)Math.Round(PipEdgeMargin * scale);
            x = Math.Max(work.Left, work.Right - outerWidth - margin);
            y = Math.Max(work.Top, work.Bottom - outerHeight - margin);
        }
        else
        {
            x = window.Left + (window.Width - outerWidth) / 2;
            y = window.Top + (window.Height - outerHeight) / 2;
        }
        Win32.SetWindowPos(hwnd, 0, x, y, outerWidth, outerHeight, Win32.SwpNoZOrder | Win32.SwpNoActivate);
    }

    private void ResizePipToAspect()
    {
        double scale = DpiScale;
        Win32.Rect client = Win32.GetClientRect(hwnd);
        double longEdge = Math.Max(client.Width / scale, client.Height / scale - PipBar.Height);
        SizePip(Math.Max(longEdge, PipMinLongEdge), false);
    }

    private void FitWindowToVideo()
    {
        if (videoWidth <= 0 || videoHeight <= 0 || WindowState != WindowState.Normal)
        {
            return;
        }
        ApplyWindowFit(0.95, 0.80, rememberPreSession: true);
    }

    private void FitWindowToVideoExact()
    {
        if (videoWidth <= 0 || videoHeight <= 0)
        {
            return;
        }
        if (fullscreen)
        {
            ToggleFullscreen();
        }
        if (pip)
        {
            ResizePipToAspect();
            return;
        }
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
        }
        double scale = DpiScale;
        Win32.Rect work = Win32.GetWorkArea(hwnd);
        Win32.Rect window = Win32.GetWindowRect(hwnd);
        Win32.Rect client = Win32.GetClientRect(hwnd);
        double sideWidth = (ControlsWanted ? PanelWidth : ShowControlsStrip.Width) +
            (NavRail.Visibility == Visibility.Visible ? NavRail.Width : 0);
        int chromeWidth = window.Width - client.Width + (int)Math.Round(sideWidth * scale);
        int chromeHeight = window.Height - client.Height;
        (int shownWidth, int shownHeight) = rotation is 90 or 270
            ? (videoHeight, videoWidth) : (videoWidth, videoHeight);

        int maxVideoW = Math.Max(1, work.Width - chromeWidth);
        int maxVideoH = Math.Max(1, work.Height - chromeHeight);
        int targetH = Math.Clamp(client.Height, Math.Min((int)Math.Round(MinHeight * scale) - chromeHeight, maxVideoH), maxVideoH);
        int targetW = (int)((long)targetH * shownWidth / shownHeight);
        if (targetW > maxVideoW)
        {
            targetW = maxVideoW;
            targetH = (int)((long)targetW * shownHeight / shownWidth);
        }

        int outerWidth = Math.Clamp(targetW + chromeWidth, Math.Min((int)Math.Round(MinWidth * scale), work.Width), work.Width);
        int outerHeight = Math.Clamp(targetH + chromeHeight, Math.Min((int)Math.Round(MinHeight * scale), work.Height), work.Height);
        int x = Math.Clamp((window.Left + window.Right - outerWidth) / 2, work.Left, work.Right - outerWidth);
        int y = Math.Clamp((window.Top + window.Bottom - outerHeight) / 2, work.Top, work.Bottom - outerHeight);
        Win32.SetWindowPos(hwnd, 0, x, y, outerWidth, outerHeight, Win32.SwpNoZOrder | Win32.SwpNoActivate);
        fittedRect = Win32.GetWindowRect(hwnd);
        fitsUntouched = false;
    }

    private void ApplyWindowFit(double workWidthRatio, double workHeightRatio, bool rememberPreSession)
    {
        double scale = DpiScale;
        Win32.Rect work = Win32.GetWorkArea(hwnd);
        Win32.Rect window = Win32.GetWindowRect(hwnd);
        Win32.Rect client = Win32.GetClientRect(hwnd);
        double sideWidth = (ControlsWanted ? PanelWidth : ShowControlsStrip.Width) +
            (NavRail.Visibility == Visibility.Visible ? NavRail.Width : 0);
        int chromeWidth = window.Width - client.Width + (int)Math.Round(sideWidth * scale);
        int chromeHeight = window.Height - client.Height;
        (int shownWidth, int shownHeight) = rotation is 90 or 270
            ? (videoHeight, videoWidth) : (videoWidth, videoHeight);

        int maxWidth = Math.Max(1, (int)(work.Width * workWidthRatio) - chromeWidth);
        int maxHeight = Math.Max(1, (int)(work.Height * workHeightRatio) - chromeHeight);
        int targetWidth = maxWidth;
        int targetHeight = (int)((long)targetWidth * shownHeight / shownWidth);
        if (targetHeight > maxHeight)
        {
            targetHeight = maxHeight;
            targetWidth = (int)((long)targetHeight * shownWidth / shownHeight);
        }

        int outerWidth = Math.Clamp(targetWidth + chromeWidth, Math.Min((int)Math.Round(MinWidth * scale), work.Width), work.Width);
        int outerHeight = Math.Clamp(targetHeight + chromeHeight, Math.Min((int)Math.Round(MinHeight * scale), work.Height), work.Height);
        int x = Math.Clamp((window.Left + window.Right - outerWidth) / 2, work.Left, work.Right - outerWidth);
        int y = Math.Clamp((window.Top + window.Bottom - outerHeight) / 2, work.Top, work.Bottom - outerHeight);
        if (rememberPreSession)
        {
            if (preSessionRect == null)
            {
                preSessionRect = window;
                preSessionScale = scale;
                fitsUntouched = true;
            }
            else if (!window.Matches(fittedRect))
            {
                fitsUntouched = false;
            }
        }
        Win32.SetWindowPos(hwnd, 0, x, y, outerWidth, outerHeight, Win32.SwpNoZOrder | Win32.SwpNoActivate);
        fittedRect = Win32.GetWindowRect(hwnd);
    }

    private void RestorePreSessionSize()
    {
        if (preSessionRect is not Win32.Rect before)
        {
            return;
        }
        preSessionRect = null;
        if (WindowState != WindowState.Normal)
        {
            return;
        }
        Win32.Rect now = Win32.GetWindowRect(hwnd);
        double rescale = DpiScale / preSessionScale;
        int width = (int)Math.Round(before.Width * rescale);
        int height = (int)Math.Round(before.Height * rescale);
        bool untouched = fitsUntouched && rescale == 1 && now.Matches(fittedRect);
        int x = untouched ? before.Left : now.Left + (now.Width - width) / 2;
        int y = untouched ? before.Top : now.Top + (now.Height - height) / 2;
        Win32.SetWindowPos(hwnd, 0, x, y, width, height, Win32.SwpNoZOrder | Win32.SwpNoActivate);
        Win32.KeepOnDesktop(hwnd);
    }

    private unsafe nint WndProc(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Win32.WmSizing && pip)
        {
            ConstrainPipRect((int)wParam, (Win32.Rect*)lParam);
            handled = true;
            return 1;
        }
        return 0;
    }

    private unsafe void ConstrainPipRect(int edge, Win32.Rect* rect)
    {
        double aspect = PipAspect();
        double scale = DpiScale;
        Win32.Rect window = Win32.GetWindowRect(hwnd);
        Win32.Rect client = Win32.GetClientRect(hwnd);
        int chromeWidth = window.Width - client.Width;
        int chromeHeight = window.Height - client.Height + (int)Math.Round(PipBar.Height * scale);
        int width = rect->Width - chromeWidth;
        int height = rect->Height - chromeHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        bool left = edge is Win32.WmszLeft or Win32.WmszTopLeft or Win32.WmszBottomLeft;
        bool right = edge is Win32.WmszRight or Win32.WmszTopRight or Win32.WmszBottomRight;
        bool top = edge is Win32.WmszTop or Win32.WmszTopLeft or Win32.WmszTopRight;
        bool bottom = edge is Win32.WmszBottom or Win32.WmszBottomLeft or Win32.WmszBottomRight;

        int widthFromHeight = (int)(height * aspect + 0.5);
        int heightFromWidth = (int)(width / aspect + 0.5);
        bool driveFromWidth = !top && !bottom;
        if ((left || right) && (top || bottom))
        {
            driveFromWidth = Math.Abs(heightFromWidth - height) <= Math.Abs(widthFromHeight - width);
        }
        int adjustedWidth = driveFromWidth ? width : widthFromHeight;
        int adjustedHeight = driveFromWidth ? heightFromWidth : height;
        int minimumLongEdge = (int)Math.Round(PipMinLongEdge * scale);
        int minimumWidth = aspect >= 1 ? minimumLongEdge : (int)(minimumLongEdge * aspect + 0.5);
        int minimumHeight = aspect >= 1 ? (int)(minimumLongEdge / aspect + 0.5) : minimumLongEdge;
        if (adjustedWidth < minimumWidth || adjustedHeight < minimumHeight)
        {
            adjustedWidth = minimumWidth;
            adjustedHeight = minimumHeight;
        }
        adjustedWidth += chromeWidth;
        adjustedHeight += chromeHeight;

        if (left) rect->Left = rect->Right - adjustedWidth;
        else if (right) rect->Right = rect->Left + adjustedWidth;
        else
        {
            int centerX = (rect->Left + rect->Right) / 2;
            rect->Left = centerX - adjustedWidth / 2;
            rect->Right = rect->Left + adjustedWidth;
        }
        if (top) rect->Top = rect->Bottom - adjustedHeight;
        else if (bottom) rect->Bottom = rect->Top + adjustedHeight;
        else
        {
            int centerY = (rect->Top + rect->Bottom) / 2;
            rect->Top = centerY - adjustedHeight / 2;
            rect->Bottom = rect->Top + adjustedHeight;
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (quitting)
        {
            return;
        }
        e.Cancel = true;
        if (connected || streaming)
        {
            RequestDisconnect(fromWindowClose: true);
        }
        else if (settings.MinimizeOnClose)
        {
            Hide();
        }
        else
        {
            Dispatcher.BeginInvoke(() => Quit());
        }
    }

    private void RequestDisconnect(bool fromWindowClose)
    {
        if (!connected && !streaming)
        {
            return;
        }
        if (!settings.ConfirmDisconnect)
        {
            if (fromWindowClose && settings.MinimizeOnClose)
            {
                Hide();
                return;
            }
            EndSession();
            return;
        }

        ConfirmDisconnectWindow dialog = new(
            DisplayConnectedName, allowMinimizeToTray: fromWindowClose && settings.MinimizeOnClose)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        if (dialog.DontAskAgain && dialog.Choice != DisconnectChoice.Cancel)
        {
            settings.ConfirmDisconnect = false;
            SettingsPageView.SyncFromSettings();
            ScheduleSave();
        }
        if (dialog.Choice == DisconnectChoice.Disconnect)
        {
            EndSession();
        }
        else if (dialog.Choice == DisconnectChoice.HideToTray)
        {
            Hide();
        }
    }

    private void EndSession()
    {
        sessionEndRequested = DateTime.UtcNow;
        Native.Disconnect();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ShortcutsPageView.IsCapturing)
        {
            e.Handled = ShortcutsPageView.HandleCaptureKey(e);
            return;
        }
        if (e.IsRepeat)
        {
            return;
        }
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;
        bool ctrl = (modifiers & ModifierKeys.Control) != 0;
        bool shift = (modifiers & ModifierKeys.Shift) != 0;
        bool alt = (modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0;
        if (!ctrl && !alt && IsTextInputFocused() && key != Key.Escape && key != Key.F1)
        {
            return;
        }
        if (HandleShortcut(KeyInterop.VirtualKeyFromKey(key), ctrl, shift, alt))
        {
            e.Handled = true;
        }
    }

    private void PipBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void HideControls_Click(object sender, RoutedEventArgs e) => SetShowControls(false);

    private void ShowControls_Click(object sender, RoutedEventArgs e) => SetShowControls(true);

    private void ExitPip_Click(object sender, RoutedEventArgs e) => SetPictureInPicture(false);

    private void Rotate_Click(object sender, RoutedEventArgs e) => Rotate();

    private void ResetView_Click(object sender, RoutedEventArgs e)
    {
        Native.ResetView();
        rotation = 0;
    }

    private void FitVideo_Click(object sender, RoutedEventArgs e) => FitWindowToVideoExact();

    private void Pip_Click(object sender, RoutedEventArgs e) => SetPictureInPicture(!pip);

    private void AlwaysOnTop_Click(object sender, RoutedEventArgs e)
    {
        settings.AlwaysOnTop = AlwaysOnTopToggle.IsChecked == true;
        Topmost = pip || settings.AlwaysOnTop;
        ScheduleSave();
    }

    private void Privacy_Click(object sender, RoutedEventArgs e)
    {
        SetCapturePrivacy(PrivacyToggle.IsChecked == true);
        RefreshControls();
    }

    private async void Screenshot_Click(object sender, RoutedEventArgs e) => await SaveScreenshotAsync();

    private unsafe Task SaveScreenshotAsync()
    {
        if (!VideoShown)
        {
            return Task.CompletedTask;
        }
        int width = 0;
        int height = 0;
        int required = Native.CopyFrameBgra(null, 0, &width, &height);
        if (required <= 0 || width <= 0 || height <= 0)
        {
            return Task.CompletedTask;
        }
        byte[] bgra = new byte[required];
        int written;
        fixed (byte* ptr = bgra)
        {
            written = Native.CopyFrameBgra(ptr, bgra.Length, &width, &height);
        }
        if (written <= 0 || width <= 0 || height <= 0)
        {
            return Task.CompletedTask;
        }

        string folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            AppBranding.ScreenshotFolderName);
        string baseName = $"{AppBranding.ScreenshotPrefix}_{DateTime.Now:yyyyMMdd_HHmmss}";
        int outW = width;
        int outH = height;

        return Task.Run(() =>
        {
            Directory.CreateDirectory(folder);
            string filePath = System.IO.Path.Combine(folder, baseName + ".png");
            int suffix = 1;
            while (File.Exists(filePath))
            {
                filePath = System.IO.Path.Combine(folder, $"{baseName}_{suffix++}.png");
            }
            BitmapSource bitmap = BitmapSource.Create(
                outW, outH, 96, 96, PixelFormats.Bgra32, null, bgra, outW * 4);
            bitmap.Freeze();
            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using FileStream stream = File.Create(filePath);
            encoder.Save(stream);
            return filePath;
        }).ContinueWith(t =>
        {
            if (quitting)
            {
                return;
            }
            if (t.IsFaulted)
            {
                App.LogError("screenshot", t.Exception?.GetBaseException() ?? (object)"unknown");
                MessageBox.Show(this,
                    "スクリーンショットを保存できませんでした。\nピクチャフォルダの書き込み権限を確認してください。",
                    AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            lastScreenshotPath = t.Result;
            ScreenshotBannerText.Text = "保存しました";
            ScreenshotBanner.Visibility = Visibility.Visible;
            if (!controlsPanelShown)
            {
                SetShowControls(true);
            }
            screenshotBannerTimer.Stop();
            screenshotBannerTimer.Start();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void OpenScreenshotFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(lastScreenshotPath) && File.Exists(lastScreenshotPath))
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe")
                {
                    Arguments = $"/select,\"{lastScreenshotPath}\"",
                    UseShellExecute = true,
                })?.Dispose();
                return;
            }
            catch (Exception)
            {
            }
        }
        string folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            AppBranding.ScreenshotFolderName);
        if (Directory.Exists(folder))
        {
            App.OpenExternal(folder);
        }
    }

    private void ScreenCast_Click(object sender, RoutedEventArgs e)
    {
        settings.ScreenCastEnabled = ScreenCastCheck.IsChecked == true;
        settings.ScreenCastHideInterface = HideInterfaceCheck.IsChecked == true;
        settings.ScreenCastCropToVideo = CropCheck.IsChecked == true;
        ApplySettings();
    }

    private void Quality_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingControls || QualityCombo.SelectedIndex < 0)
        {
            return;
        }
        sessionQualityPreset = QualityCombo.SelectedIndex;
        if (!connected)
        {
            settings.QualityPreset = sessionQualityPreset;
        }
        else if (deviceStore.FindByKey(currentDeviceKey) is not { QualityPreset: not null })
        {
            settings.QualityPreset = sessionQualityPreset;
        }
        ApplySettings();
    }

    private void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingControls)
        {
            return;
        }
        SetVolume((int)Math.Round(((Slider)sender).Value));
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void Disconnect_Click(object sender, RoutedEventArgs e) => RequestDisconnect(fromWindowClose: false);

    private async void RestartBonjourAsync()
    {
        try
        {
            HomePageView.SetBonjourButtonEnabled(false);
            BonjourRestartResult result;
            try
            {
                result = await Task.Run(BonjourService.Restart);
            }
            finally
            {
                HomePageView.SetBonjourButtonEnabled(true);
            }
            if (quitting)
            {
                return;
            }
            if (result == BonjourRestartResult.Restarted)
            {
                receptionPaused = false;
                UpdateTrayPauseMenu();
                Native.RestartReceiver();
                await RefreshDiagnosticsAsync();
            }
            else if (result == BonjourRestartResult.Failed)
            {
                MessageBox.Show(this,
                    "Bonjour サービスを再起動できませんでした。\nWindows の「サービス (services.msc)」から手動で再起動してください。",
                    AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        catch (Exception error)
        {
            App.LogError("bonjour", error);
        }
    }

    private async void HandleBannerActionAsync(string action)
    {
        HomePageView.SetBannerActionEnabled(false);
        try
        {
            switch (action)
            {
                case "bonjour":
                    BonjourRestartResult bj = await Task.Run(BonjourService.Restart);
                    if (bj == BonjourRestartResult.Restarted)
                    {
                        receptionPaused = false;
                        UpdateTrayPauseMenu();
                        Native.RestartReceiver();
                    }
                    else if (bj == BonjourRestartResult.Failed)
                    {
                        MessageBox.Show(this,
                            "Bonjour サービスを再起動できませんでした。\nservices.msc から手動で再起動してください。",
                            AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    break;
                case "firewall_allow":
                    if (Environment.ProcessPath is string allowPath)
                    {
                        await Task.Run(() => Firewall.AllowProgram(allowPath));
                    }
                    break;
                case "firewall_repair":
                    if (Environment.ProcessPath is string repairPath)
                    {
                        await Task.Run(() => Firewall.RepairBlockAndAllow(repairPath));
                    }
                    break;
                case "set_private":
                    if (diagnostics.Network.InterfaceIndex is int idx)
                    {
                        await Task.Run(() => Firewall.SetNetworkPrivate(idx));
                    }
                    break;
                case "vpn":
                    App.OpenExternal("ms-settings:network-vpn");
                    return;
            }
            await RefreshDiagnosticsAsync();
        }
        catch (Exception error)
        {
            App.LogError("banner", error);
        }
        finally
        {
            HomePageView.SetBannerActionEnabled(true);
        }
    }

    private async void IgnoreVpnAsync()
    {
        if (!settings.IgnoreVpnAdapters(diagnostics.Network.ActiveVpnAdapters))
        {
            return;
        }
        ScheduleSave();
        SettingsPageView.SyncFromSettings();
        await RefreshDiagnosticsAsync();
    }
}
