using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace AirPlayServer;

public partial class DiagnosticsPage : UserControl
{
    private Settings? settings;
    private Action? onSettingsChanged;
    private Action<DiagnosticSnapshot>? onSnapshotUpdated;
    private Func<bool>? getReceptionPaused;
    private Func<string>? getHostName;
    private Func<IEnumerable<string?>>? getExtraSensitiveTokens;
    private bool isStartupFlow;
    private bool checking;
    private bool installingBonjour;
    private bool waitingExternalReturn;
    private CancellationTokenSource? bonjourDownloadCts;
    private string? lastReportPath;

    public DiagnosticsPage()
    {
        InitializeComponent();
    }

    internal DiagnosticSnapshot? LatestSnapshot { get; private set; }
    internal bool IsInstallingBonjour => installingBonjour;

    internal void CancelBonjourDownload()
    {
        bonjourDownloadCts?.Cancel();
    }

    internal void Initialize(
        DiagnosticSnapshot initialSnapshot,
        Settings settings,
        bool isStartupFlow,
        Action? onSettingsChanged = null,
        Action<DiagnosticSnapshot>? onSnapshotUpdated = null,
        Func<bool>? getReceptionPaused = null,
        Func<string>? getHostName = null,
        Func<IEnumerable<string?>>? getExtraSensitiveTokens = null)
    {
        this.settings = settings;
        this.isStartupFlow = isStartupFlow;
        this.onSettingsChanged = onSettingsChanged;
        this.onSnapshotUpdated = onSnapshotUpdated;
        this.getReceptionPaused = getReceptionPaused;
        this.getHostName = getHostName;
        this.getExtraSensitiveTokens = getExtraSensitiveTokens;

        HeaderTitle.Text = isStartupFlow ? "初期セットアップと接続チェック" : "環境チェック";
        ExportReportButton.Visibility = isStartupFlow ? Visibility.Collapsed : Visibility.Visible;
        ApplySnapshot(initialSnapshot);
    }

    internal void ApplySnapshot(DiagnosticSnapshot snapshot)
    {
        LatestSnapshot = snapshot;

        int passed = snapshot.PassedCount;
        bool allOk = !snapshot.HasAnyIssue;
        bool infoOnly = !snapshot.HasUrgentIssue && snapshot.IsPublicInfoOnly;
        SummaryText.Text = allOk
            ? "すべての項目が良好"
            : infoOnly
                ? "パブリック接続（許可済み）"
                : $"4項目中 {passed}項目が良好";
        SummaryDot.SetResourceReference(Shape.FillProperty,
            snapshot.HasCriticalIssue ? "SystemFillColorCriticalBrush"
            : allOk ? "SystemFillColorSuccessBrush"
            : infoOnly ? "AccentFillColorDefaultBrush"
            : "SystemFillColorCautionBrush");

        // 1. Bonjour
        switch (snapshot.BonjourStatus)
        {
            case 0:
                SetCardState(BonjourIcon, "\uE73E", "SystemFillColorSuccessBrush");
                BonjourDetail.Text = "Bonjour サービスは稼働中です。iPhone / iPad からこの PC を自動検出できます。";
                BonjourInstallButton.Visibility = Visibility.Collapsed;
                BonjourInstallNote.Visibility = Visibility.Collapsed;
                BonjourActionButton.Visibility = Visibility.Collapsed;
                BonjourGuide.Visibility = Visibility.Collapsed;
                BonjourErrorBanner.Visibility = Visibility.Collapsed;
                break;
            case Native.BonjourMissing:
                SetCardState(BonjourIcon, "\uEA39", "SystemFillColorCriticalBrush");
                BonjourDetail.Text = "Apple Bonjour が未導入です。AirPlay 機器を検出するために必要です。";
                BonjourInstallButton.Visibility = Visibility.Visible;
                BonjourInstallNote.Visibility = Visibility.Visible;
                BonjourActionButton.Content = "公式ページをブラウザで開く";
                BonjourActionButton.Visibility = Visibility.Visible;
                BonjourGuide.Visibility = Visibility.Visible;
                break;
            default:
                SetCardState(BonjourIcon, "\uEA39", "SystemFillColorCriticalBrush");
                BonjourDetail.Text = snapshot.BonjourStatus == Native.BonjourStopped
                    ? "Bonjour サービスが停止しています。ワンクリックで起動できます（管理者権限）。"
                    : $"Bonjour サービスを起動できませんでした（エラーコード: {snapshot.BonjourError}）。";
                BonjourInstallButton.Visibility = Visibility.Collapsed;
                BonjourInstallNote.Visibility = Visibility.Collapsed;
                BonjourActionButton.Content = "サービスを起動";
                BonjourActionButton.Visibility = Visibility.Visible;
                BonjourGuide.Visibility = Visibility.Collapsed;
                break;
        }

        // 2. Network profile
        string netLabel = !string.IsNullOrWhiteSpace(snapshot.Network.WifiSsid)
            ? snapshot.Network.WifiSsid
            : !string.IsNullOrWhiteSpace(snapshot.Network.ProfileName)
                ? snapshot.Network.ProfileName
                : "現在のネットワーク";

        if (snapshot.Network.ConnectionKind == NetworkConnectionKind.Disconnected)
        {
            SetCardState(NetworkIcon, "\uE7BA", "SystemFillColorCautionBrush");
            NetworkDetail.Text = "ネットワークに接続されていません。Wi-Fi または有線 LAN に接続してから再チェックしてください。";
            NetworkCaution.Visibility = Visibility.Collapsed;
            SetPrivateButton.Visibility = Visibility.Collapsed;
            OpenNetworkSettingsButton.Visibility = Visibility.Visible;
        }
        else if (snapshot.IsPublicInfoOnly)
        {
            SetCardState(NetworkIcon, "\uE946", "AccentFillColorDefaultBrush");
            NetworkDetail.Text = $"「{netLabel}」はパブリック設定ですが、ファイアウォールで受信許可済みのため使える場合があります。接続できない場合のみ、自宅など信頼できるネットワークでプライベートへ変更してください。";
            NetworkCaution.Visibility = Visibility.Visible;
            SetPrivateButton.Visibility = snapshot.Network.InterfaceIndex.HasValue
                ? Visibility.Visible : Visibility.Collapsed;
            OpenNetworkSettingsButton.Visibility = Visibility.Visible;
        }
        else if (snapshot.NetworkIsPublic)
        {
            SetCardState(NetworkIcon, "\uE7BA", "SystemFillColorCautionBrush");
            NetworkDetail.Text = $"「{netLabel}」が「パブリック」に設定されています。パブリック環境では AirPlay 通信が制限される場合があります。";
            NetworkCaution.Visibility = Visibility.Visible;
            SetPrivateButton.Visibility = snapshot.Network.InterfaceIndex.HasValue
                ? Visibility.Visible : Visibility.Collapsed;
            OpenNetworkSettingsButton.Visibility = Visibility.Visible;
        }
        else if (snapshot.NetworkProfileOk)
        {
            string categoryText = snapshot.Network.ProfileCategory == NetworkProfileCategory.Domain
                ? "ドメイン" : "プライベート";
            SetCardState(NetworkIcon, "\uE73E", "SystemFillColorSuccessBrush");
            NetworkDetail.Text = $"「{netLabel}」は{categoryText}ネットワークに設定されています。";
            NetworkCaution.Visibility = Visibility.Collapsed;
            SetPrivateButton.Visibility = Visibility.Collapsed;
            OpenNetworkSettingsButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            SetCardState(NetworkIcon, "\uE7BA", "SystemFillColorCautionBrush");
            NetworkDetail.Text = $"「{netLabel}」の種別を取得できませんでした。必要に応じて Windows の設定で確認してください。";
            NetworkCaution.Visibility = Visibility.Collapsed;
            SetPrivateButton.Visibility = Visibility.Collapsed;
            OpenNetworkSettingsButton.Visibility = Visibility.Visible;
        }

        // 3. Firewall（現在の実行ファイル名を明示）
        string exeName = !string.IsNullOrEmpty(Environment.ProcessPath)
            ? System.IO.Path.GetFileName(Environment.ProcessPath)
            : AppBranding.ExecutableName;
        FirewallTitle.Text = $"Windows ファイアウォール（{exeName}）";

        switch (snapshot.FirewallStatus)
        {
            case FirewallStatus.Allowed:
                SetCardState(FirewallIcon, "\uE73E", "SystemFillColorSuccessBrush");
                FirewallDetail.Text = $"Windows ファイアウォールで {exeName} の受信通信が許可されています。";
                FirewallActionButton.Visibility = Visibility.Collapsed;
                OpenFirewallConsoleButton.Visibility = Visibility.Collapsed;
                break;
            case FirewallStatus.Blocked:
                SetCardState(FirewallIcon, "\uE7BA", "SystemFillColorCautionBrush");
                FirewallDetail.Text = $"{exeName} の受信許可ルールがありません（以前の AirPlayServer.exe の規則とは別に登録が必要です）。";
                FirewallActionButton.Content = "通信を許可";
                FirewallActionButton.Visibility = Visibility.Visible;
                OpenFirewallConsoleButton.Visibility = Visibility.Collapsed;
                break;
            case FirewallStatus.BlockedByRule:
                SetCardState(FirewallIcon, "\uE7BA", "SystemFillColorCautionBrush");
                FirewallDetail.Text = $"{exeName} をブロックする受信規則が存在します。ブロック規則を削除して許可を追加してください。";
                FirewallActionButton.Content = "ブロックを解除して許可";
                FirewallActionButton.Visibility = Visibility.Visible;
                OpenFirewallConsoleButton.Visibility = Visibility.Visible;
                break;
            case FirewallStatus.PublicNetwork:
                SetCardState(FirewallIcon, "\uE7BA", "SystemFillColorCautionBrush");
                FirewallDetail.Text = $"ネットワークが「パブリック」のため制限されています。上のネットワーク設定をプライベートに変更するか、{exeName} の規則を確認してください。";
                FirewallActionButton.Visibility = Visibility.Collapsed;
                OpenFirewallConsoleButton.Visibility = Visibility.Collapsed;
                break;
            default:
                SetCardState(FirewallIcon, "\uE73E", "SystemFillColorSuccessBrush");
                FirewallDetail.Text = "ファイアウォールの状態を取得できませんでした（必要に応じて詳細規則から確認してください）。";
                FirewallActionButton.Visibility = Visibility.Collapsed;
                OpenFirewallConsoleButton.Visibility = Visibility.Visible;
                break;
        }

        // 4. VPN
        if (snapshot.VpnDetected)
        {
            string names = string.Join("、", snapshot.Network.ActiveVpnAdapters);
            SetCardState(VpnIcon, "\uE7BA", "SystemFillColorCautionBrush");
            VpnDetail.Text = $"VPN / 仮想ネットワーク（{names}）が有効です。iPhone の一覧に表示されない場合は一時的にオフにしてください。";
            OpenVpnSettingsButton.Visibility = Visibility.Visible;
            IgnoreVpnButton.Visibility = Visibility.Visible;
        }
        else
        {
            SetCardState(VpnIcon, "\uE73E", "SystemFillColorSuccessBrush");
            VpnDetail.Text = settings != null && settings.IgnoredVpnAdapters.Count > 0
                ? $"干渉する VPN は検出されませんでした（無視中: {string.Join("、", settings.IgnoredVpnAdapters)}）。"
                : "VPN や干渉しそうな仮想ネットワークは検出されませんでした。";
            OpenVpnSettingsButton.Visibility = Visibility.Collapsed;
            IgnoreVpnButton.Visibility = Visibility.Collapsed;
        }

        // Hint text (for startup modal or general note)
        if (isStartupFlow && !snapshot.BonjourOk)
        {
            ActionHintText.Text = "続行するには Apple Bonjour のインストールまたはサービス起動を完了してください。";
            ActionHintText.Visibility = Visibility.Visible;
        }
        else if (isStartupFlow && !allOk)
        {
            ActionHintText.Text = "警告項目は「あとで設定する」でスキップして、ホーム画面からでも修復できます。";
            ActionHintText.Visibility = Visibility.Visible;
        }
        else
        {
            ActionHintText.Visibility = Visibility.Collapsed;
        }
    }

    internal async Task OnHostActivatedAsync()
    {
        if (!waitingExternalReturn)
        {
            return;
        }
        waitingExternalReturn = false;
        await RunRecheckAsync();
    }

    internal async Task RunRecheckAsync()
    {
        if (checking || settings == null)
        {
            return;
        }
        checking = true;
        RecheckButton.IsEnabled = false;
        CheckingText.Visibility = Visibility.Visible;
        UiAnimations.SetSpinningLoop(RecheckIcon, true);
        try
        {
            DiagnosticSnapshot snapshot = await EnvironmentDiagnostics.RunAsync(
                Environment.ProcessPath, settings.IgnoredVpnAdapters);
            ApplySnapshot(snapshot);
            onSnapshotUpdated?.Invoke(snapshot);
        }
        catch (Exception e)
        {
            App.LogError("diagnostics", e);
        }
        finally
        {
            checking = false;
            UiAnimations.SetSpinningLoop(RecheckIcon, false);
            RecheckButton.IsEnabled = true;
            CheckingText.Visibility = Visibility.Collapsed;
        }
    }

    private static void SetCardState(TextBlock icon, string glyph, string brushKey)
    {
        icon.Text = glyph;
        icon.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    private async void Recheck_Click(object sender, RoutedEventArgs e)
    {
        await RunRecheckAsync();
    }

    private async void BonjourInstall_Click(object sender, RoutedEventArgs e)
    {
        if (installingBonjour)
        {
            return;
        }
        // すでに稼働中の場合は絶対に上書きダウンロードしない。
        await RunRecheckAsync();
        if (LatestSnapshot?.BonjourOk == true)
        {
            return;
        }

        installingBonjour = true;
        BonjourInstallButton.IsEnabled = false;
        BonjourActionButton.IsEnabled = false;
        RecheckButton.IsEnabled = false;
        BonjourErrorBanner.Visibility = Visibility.Collapsed;
        BonjourProgressPanel.Visibility = Visibility.Visible;
        BonjourCancelButton.IsEnabled = true;
        BonjourProgressBar.IsIndeterminate = true;
        BonjourProgressText.Text = "準備しています...";

        using CancellationTokenSource cts = new();
        bonjourDownloadCts = cts;
        var progress = new Progress<BonjourDownloadProgress>(p =>
        {
            BonjourProgressText.Text = p.StageText;
            BonjourProgressBar.IsIndeterminate = p.IsIndeterminate;
            if (!p.IsIndeterminate && p.Percent.HasValue)
            {
                BonjourProgressBar.Value = p.Percent.Value;
            }
            if (p.StageText.Contains("実行しています", StringComparison.Ordinal))
            {
                BonjourCancelButton.IsEnabled = false;
            }
        });

        try
        {
            BonjourInstallResult result = await BonjourInstaller.DownloadVerifyAndInstallAsync(
                isBonjourAlreadyRunning: IsBonjourRunning,
                progress,
                cts.Token);

            if (result.Outcome == BonjourInstallOutcome.Installed ||
                result.Outcome == BonjourInstallOutcome.AlreadyInstalled)
            {
                await RunRecheckAsync();
                if (LatestSnapshot?.BonjourOk != true)
                {
                    BonjourErrorText.Text = "インストーラーは終了しましたが、Bonjour サービスの稼働を確認できませんでした。少し待ってから「すべて再チェック」を押すか、公式ページから手動でお試しください。";
                    BonjourErrorBanner.Visibility = Visibility.Visible;
                }
            }
            else if (result.Outcome == BonjourInstallOutcome.Cancelled)
            {
                BonjourErrorText.Text = result.Message;
                BonjourErrorBanner.Visibility = Visibility.Visible;
            }
            else
            {
                BonjourErrorText.Text = !string.IsNullOrEmpty(result.Detail)
                    ? $"{result.Message}\n詳細: {result.Detail}\n下の「公式ページをブラウザで開く」から手動でダウンロードすることもできます。"
                    : $"{result.Message}\n下の「公式ページをブラウザで開く」から手動でダウンロードすることもできます。";
                BonjourErrorBanner.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            bonjourDownloadCts = null;
            installingBonjour = false;
            BonjourProgressPanel.Visibility = Visibility.Collapsed;
            BonjourInstallButton.IsEnabled = true;
            BonjourActionButton.IsEnabled = true;
            RecheckButton.IsEnabled = true;
        }
    }

    private static unsafe bool IsBonjourRunning()
    {
        uint err = 0;
        return Native.CheckBonjour(&err) == 0;
    }

    private void BonjourCancel_Click(object sender, RoutedEventArgs e)
    {
        BonjourCancelButton.IsEnabled = false;
        bonjourDownloadCts?.Cancel();
    }

    private async void BonjourAction_Click(object sender, RoutedEventArgs e)
    {
        if (LatestSnapshot == null)
        {
            return;
        }
        if (LatestSnapshot.BonjourStatus == Native.BonjourMissing)
        {
            waitingExternalReturn = true;
            if (!App.OpenExternal(AppBranding.BonjourDownloadUrl))
            {
                MessageBox.Show(OwnerWindow,
                    $"ダウンロードページを開けませんでした。以下の URL から入手してください。\n\n{AppBranding.BonjourDownloadUrl}",
                    AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            return;
        }

        BonjourActionButton.IsEnabled = false;
        try
        {
            BonjourRestartResult result = await Task.Run(BonjourService.Restart);
            if (result == BonjourRestartResult.Failed)
            {
                MessageBox.Show(OwnerWindow,
                    "Bonjour サービスを起動できませんでした。\nWindows の「サービス (services.msc)」から「Bonjour Service」を手動で開始してください。",
                    AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            await RunRecheckAsync();
        }
        finally
        {
            BonjourActionButton.IsEnabled = true;
        }
    }

    private async void SetPrivate_Click(object sender, RoutedEventArgs e)
    {
        if (LatestSnapshot?.Network.InterfaceIndex is not int index)
        {
            return;
        }
        SetPrivateButton.IsEnabled = false;
        try
        {
            FirewallChange result = await Task.Run(() => Firewall.SetNetworkPrivate(index));
            if (result == FirewallChange.Failed)
            {
                MessageBox.Show(OwnerWindow,
                    "ネットワークプロファイルを変更できませんでした。\n「Windows 設定を開く」から手動で「プライベート」に切り替えてください。",
                    AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            await RunRecheckAsync();
        }
        finally
        {
            SetPrivateButton.IsEnabled = true;
        }
    }

    private void OpenNetworkSettings_Click(object sender, RoutedEventArgs e)
    {
        waitingExternalReturn = true;
        string uri = LatestSnapshot?.Network.ConnectionKind == NetworkConnectionKind.WiFi
            ? "ms-settings:network-wifi" : "ms-settings:network-status";
        if (!App.OpenExternal(uri))
        {
            App.OpenExternal("ms-settings:network-status");
        }
    }

    private async void FirewallAction_Click(object sender, RoutedEventArgs e)
    {
        if (LatestSnapshot == null || Environment.ProcessPath is not string program)
        {
            return;
        }
        FirewallActionButton.IsEnabled = false;
        try
        {
            FirewallChange result = LatestSnapshot.FirewallStatus == FirewallStatus.BlockedByRule
                ? await Task.Run(() => Firewall.RepairBlockAndAllow(program))
                : await Task.Run(() => Firewall.AllowProgram(program));

            if (result == FirewallChange.Declined)
            {
                return;
            }
            if (result == FirewallChange.Failed)
            {
                MessageBox.Show(OwnerWindow,
                    "ファイアウォールの規則を更新できませんでした。\n「詳細規則を開く」から手動で許可してください。",
                    AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            await RunRecheckAsync();
        }
        finally
        {
            FirewallActionButton.IsEnabled = true;
        }
    }

    private void OpenFirewallConsole_Click(object sender, RoutedEventArgs e)
    {
        waitingExternalReturn = true;
        App.OpenExternal(Firewall.RulesConsole);
    }

    private void OpenVpnSettings_Click(object sender, RoutedEventArgs e)
    {
        waitingExternalReturn = true;
        App.OpenExternal("ms-settings:network-vpn");
    }

    private async void IgnoreVpn_Click(object sender, RoutedEventArgs e)
    {
        if (settings == null || LatestSnapshot == null ||
            !settings.IgnoreVpnAdapters(LatestSnapshot.Network.ActiveVpnAdapters))
        {
            return;
        }
        settings.TrySave(out _);
        onSettingsChanged?.Invoke();
        await RunRecheckAsync();
    }

    private void ExportReport_Click(object sender, RoutedEventArgs e)
    {
        if (LatestSnapshot == null || settings == null)
        {
            return;
        }
        SaveFileDialog dialog = new()
        {
            Title = "診断レポートを保存（マスク済み）",
            Filter = "テキスト ファイル (*.txt)|*.txt",
            DefaultExt = ".txt",
            FileName = $"{AppBranding.ScreenshotPrefix}_Diagnostic_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
        };
        if (dialog.ShowDialog(OwnerWindow) != true)
        {
            return;
        }
        try
        {
            ApStats stats = Native.GetStats();
            string report = DiagnosticReportExporter.BuildReport(
                LatestSnapshot,
                settings,
                stats,
                getHostName?.Invoke() ?? Environment.MachineName,
                Environment.ProcessPath,
                App.DebugLogPath,
                getReceptionPaused?.Invoke() ?? false,
                getExtraSensitiveTokens?.Invoke());
            File.WriteAllText(dialog.FileName, report, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            lastReportPath = dialog.FileName;
            ReportBannerText.Text = $"保存しました: {System.IO.Path.GetFileName(dialog.FileName)}（SSID・IP・ID 等マスク済み）";
            ReportBanner.Visibility = Visibility.Visible;
            UiAnimations.SpinIcon(ExportReportIcon, 360, 320);
            UiAnimations.AnimateSlideFadeIn(ReportBanner, fromY: 6, ms: 160);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(OwnerWindow,
                $"診断レポートを保存できませんでした。\n\n{ex.Message}",
                AppBranding.AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OpenReportFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(lastReportPath) && File.Exists(lastReportPath))
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe")
                {
                    Arguments = $"/select,\"{lastReportPath}\"",
                    UseShellExecute = true,
                })?.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }

    private void DismissReportBanner_Click(object sender, RoutedEventArgs e)
    {
        ReportBanner.Visibility = Visibility.Collapsed;
    }
}
