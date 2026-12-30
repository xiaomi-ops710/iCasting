using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AirPlayServer;

public partial class SettingsPage : UserControl
{
    private Settings? settings;
    private Action? applySettings;
    private Action? openDiagnostics;
    private Action? refreshDiagnostics;
    private Action? quitRequested;
    private bool suppressEvents = true;

    public SettingsPage()
    {
        InitializeComponent();
    }

    internal event Action? CheckRequested;
    internal event Action? UpdateOptionsChanged;
    internal event Action? OpenSetupWizardRequested;

    internal unsafe void Initialize(
        Settings settings,
        string hostName,
        nint mainWindow,
        Action applySettings,
        Action openDiagnostics,
        Action refreshDiagnostics,
        Action quitRequested)
    {
        this.settings = settings;
        this.applySettings = applySettings;
        this.openDiagnostics = openDiagnostics;
        this.refreshDiagnostics = refreshDiagnostics;
        this.quitRequested = quitRequested;

        suppressEvents = true;
        int monitorWidth;
        int monitorHeight;
        Native.GetMonitorSize(mainWindow, &monitorWidth, &monitorHeight);
        MatchMonitorItem.Content = $"モニターに合わせる ({monitorWidth} × {monitorHeight})";

        string defaultName = Settings.DefaultReceiverName(hostName);
        NameDescription.Text = "ミラーリング一覧に表示される名前です。\n空欄時は " +
            (defaultName == hostName ? $"PC 名（{hostName}）" : defaultName) +
            " を使用します。";
        VersionText.Text = $"バージョン {UpdateChecker.CurrentVersion}";
        AboutTitleText.Text = $"{AppBranding.AppName}  v{UpdateChecker.CurrentVersion}";
        QuitButton.Content = $"{AppBranding.AppName} を終了";
        SyncFromSettings();
    }

    internal void SyncFromSettings()
    {
        if (settings == null)
        {
            return;
        }
        suppressEvents = true;
        NameBox.Text = settings.DeviceName;
        ResolutionCombo.SelectedIndex = settings.MatchReceiverMonitor ? 0 : 1;
        WidthBox.Text = $"{settings.CustomWidth}";
        HeightBox.Text = $"{settings.CustomHeight}";
        AutoFullscreenCheck.IsChecked = settings.AutoFullscreenOnConnect;
        ConfirmDisconnectCheck.IsChecked = settings.ConfirmDisconnect;
        ThemeCombo.SelectedIndex = settings.AppTheme switch
        {
            "dark" => 1,
            "light" => 2,
            _ => 0,
        };
        VideoStreamingCheck.IsChecked = settings.VideoStreaming;
        MinimizeOnCloseCheck.IsChecked = settings.MinimizeOnClose;
        HideOnDisconnectCheck.IsChecked = settings.HideToTrayOnDisconnect;
        AutoStartCheck.IsChecked = Settings.QueryAutoStart();
        OnDemandPinCheck.IsChecked = settings.OnDemandPin;
        RequirePinCheck.IsChecked = settings.RequirePin;
        HidePinCheck.IsChecked = settings.HidePin;
        CheckForUpdatesCheck.IsChecked = settings.CheckForUpdates;
        suppressEvents = false;
        UpdateVisibility();
        UpdateSizeHint();
    }

    internal void OnLeavingPage()
    {
        CommitCustomSize();
    }

    internal void ShowUpdateStatus(string status, bool busy)
    {
        if (settings == null)
        {
            return;
        }
        bool enabled = settings.CheckForUpdates && UpdateChecker.IsReleaseBuild;
        CheckNowButton.IsEnabled = enabled && !busy;
        CheckForUpdatesCheck.IsEnabled = UpdateChecker.IsReleaseBuild;
        LastCheckText.Text = settings.LastUpdateCheck is DateTimeOffset check
            ? $"最終確認: {check.LocalDateTime:yyyy/MM/dd HH:mm}"
            : "まだ確認していません";
        UpdateStatusText.Text = !AppBranding.EnableGitHubUpdateChecks
            ? "現在、自動更新チェックは無効になっています。最新版は配布ページでご確認ください。"
            : !UpdateChecker.IsReleaseBuild
                ? "開発ビルド（v0.0.0）のため更新チェックは無効です。"
                : !enabled
                    ? "更新チェックはオフです。"
                    : status;
        UpdateStatusText.Visibility = UpdateStatusText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateVisibility()
    {
        if (settings == null)
        {
            return;
        }
        CustomSizePanel.Visibility = settings.MatchReceiverMonitor ? Visibility.Collapsed : Visibility.Visible;
        PinDescription.Text = settings.RequirePin
            ? "新規接続時に確認ダイアログを表示し、許可後に 4 桁の PIN を表示します。"
            : "オフ — 同じネットワーク上のデバイスからそのまま接続できます。";
        VideoStreamingPinWarning.Visibility = settings.VideoStreaming && settings.RequirePin
            ? Visibility.Visible : Visibility.Collapsed;
        PinWarning.Visibility = settings.RequirePin ? Visibility.Visible : Visibility.Collapsed;
        OnDemandPinNote.Visibility = settings.RequirePin ? Visibility.Visible : Visibility.Collapsed;
        HidePinCard.Visibility = settings.RequirePin || settings.OnDemandPin
            ? Visibility.Visible : Visibility.Collapsed;
        IgnoredVpnCard.Visibility = settings.IgnoredVpnAdapters.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
        IgnoredVpnText.Text = string.Join("、", settings.IgnoredVpnAdapters);
    }

    private void CheckNow_Click(object sender, RoutedEventArgs e) => CheckRequested?.Invoke();

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressEvents || settings == null)
        {
            return;
        }
        string name = string.IsNullOrWhiteSpace(NameBox.Text) ? "" : NameBox.Text;
        string? problem = name.Length == 0 ? null
            : Encoding.UTF8.GetByteCount(name) > Native.NameMaxBytes
                ? $"名前が長すぎます（UTF-8 で最大 {Native.NameMaxBytes} バイトまで。英数字なら {Native.NameMaxBytes} 文字、ひらがな等なら約 {Native.NameMaxBytes / 3} 文字）。"
            : !Native.IsValidName(name)
                ? "漢字や制御文字は使用できません（英数字・ひらがな・カタカナが使用可能）。"
            : null;
        NameHint.Text = problem == null ? "" : $"{problem} 現在の名前が維持されます。";
        NameHint.Visibility = problem != null ? Visibility.Visible : Visibility.Collapsed;
        if (problem != null || name == settings.DeviceName)
        {
            return;
        }
        settings.DeviceName = name;
        applySettings?.Invoke();
    }

    private void Resolution_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressEvents || settings == null)
        {
            return;
        }
        settings.MatchReceiverMonitor = ResolutionCombo.SelectedIndex == 0;
        UpdateVisibility();
        applySettings?.Invoke();
    }

    private void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !IsDigits(e.Text);
    }

    private void Digits_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(DataFormats.UnicodeText) is not string text || !IsDigits(text))
        {
            e.CancelCommand();
        }
    }

    private static bool IsDigits(string text)
    {
        foreach (char c in text)
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }
        return true;
    }

    private void Size_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!suppressEvents)
        {
            UpdateSizeHint();
        }
    }

    private void Size_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitCustomSize();
        }
    }

    private void Size_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        CommitCustomSize();
    }

    private void UpdateSizeHint()
    {
        bool valid = TryReadCustomSize(out _, out _);
        string range = $"幅 {Settings.MinReceiverWidth}〜{Settings.MaxReceiverWidth}、高さ " +
            $"{Settings.MinReceiverHeight}〜{Settings.MaxReceiverHeight} px（偶数のみ）。";
        SizeHint.Text = valid ? range : $"未適用: {range}";
        SizeHint.Style = (Style)FindResource(valid ? "Description" : "Warning");
    }

    private void CommitCustomSize()
    {
        if (settings == null || !TryReadCustomSize(out int width, out int height) ||
            (width == settings.CustomWidth && height == settings.CustomHeight))
        {
            return;
        }
        settings.CustomWidth = width;
        settings.CustomHeight = height;
        applySettings?.Invoke();
    }

    private bool TryReadCustomSize(out int width, out int height)
    {
        height = 0;
        return TryReadDimension(WidthBox.Text, Settings.MinReceiverWidth, Settings.MaxReceiverWidth, out width) &&
            TryReadDimension(HeightBox.Text, Settings.MinReceiverHeight, Settings.MaxReceiverHeight, out height);
    }

    private static bool TryReadDimension(string text, int minimum, int maximum, out int value)
    {
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
            value >= minimum && value <= maximum && value % 2 == 0;
    }

    private void Theme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressEvents || settings == null || ThemeCombo.SelectedItem is not ComboBoxItem { Tag: string theme })
        {
            return;
        }
        settings.AppTheme = theme;
        App.ApplyAppTheme(theme);
        applySettings?.Invoke();
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        if (settings == null)
        {
            return;
        }
        settings.AutoFullscreenOnConnect = AutoFullscreenCheck.IsChecked == true;
        settings.ConfirmDisconnect = ConfirmDisconnectCheck.IsChecked == true;
        settings.VideoStreaming = VideoStreamingCheck.IsChecked == true;
        settings.MinimizeOnClose = MinimizeOnCloseCheck.IsChecked == true;
        settings.HideToTrayOnDisconnect = HideOnDisconnectCheck.IsChecked == true;
        settings.OnDemandPin = OnDemandPinCheck.IsChecked == true;
        settings.RequirePin = RequirePinCheck.IsChecked == true;
        settings.HidePin = HidePinCheck.IsChecked == true;
        bool check = CheckForUpdatesCheck.IsChecked == true;
        if (settings.CheckForUpdates != check)
        {
            settings.CheckForUpdates = check;
            UpdateOptionsChanged?.Invoke();
        }
        UpdateVisibility();
        applySettings?.Invoke();
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        Settings.ApplyAutoStart(AutoStartCheck.IsChecked == true);
        AutoStartCheck.IsChecked = Settings.QueryAutoStart();
    }

    private void Diagnostics_Click(object sender, RoutedEventArgs e) => openDiagnostics?.Invoke();

    private void OpenSetupWizard_Click(object sender, RoutedEventArgs e) => OpenSetupWizardRequested?.Invoke();

    private void ClearIgnoredVpn_Click(object sender, RoutedEventArgs e)
    {
        if (settings == null || !settings.ClearIgnoredVpnAdapters())
        {
            return;
        }
        applySettings?.Invoke();
        UpdateVisibility();
        refreshDiagnostics?.Invoke();
    }

    private void OpenNotices_Click(object sender, RoutedEventArgs e)
    {
        string noticesPath = Path.Combine(AppContext.BaseDirectory, "THIRD_PARTY_NOTICES.md");
        if (File.Exists(noticesPath))
        {
            App.OpenExternal(noticesPath);
            return;
        }
        string licensePath = Path.Combine(AppContext.BaseDirectory, "LICENSE");
        if (File.Exists(licensePath))
        {
            App.OpenExternal(licensePath);
            return;
        }
        App.OpenExternal(AppBranding.UpstreamRepoUrl);
    }

    private void OpenUpstream_Click(object sender, RoutedEventArgs e)
    {
        App.OpenExternal(AppBranding.UpstreamRepoUrl);
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => quitRequested?.Invoke();
}
