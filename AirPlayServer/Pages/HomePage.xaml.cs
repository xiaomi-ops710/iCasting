using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace AirPlayServer;

public partial class HomePage : UserControl
{
    private readonly DispatcherTimer copyFeedbackTimer;
    private readonly DispatcherTimer restartFeedbackTimer;
    private bool loopAllowed = true;
    private bool wantPulse;
    private bool wantAudioPulse;
    private bool pulseRunning;
    private bool audioPulseRunning;
    private bool suppressEvents;

    public HomePage()
    {
        InitializeComponent();
        copyFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        copyFeedbackTimer.Tick += (_, _) =>
        {
            copyFeedbackTimer.Stop();
            CopyFeedbackText.Visibility = Visibility.Collapsed;
        };
        restartFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        restartFeedbackTimer.Tick += (_, _) =>
        {
            restartFeedbackTimer.Stop();
            QuickRestartText.Text = "待ち受けを再起動";
            QuickRestartButton.IsEnabled = true;
        };
    }

    internal event Action? OpenDiagnosticsRequested;
    internal event Action? OpenHistoryRequested;
    internal event Action<bool>? ReceptionPauseToggled;
    internal event Action? RestartReceiverRequested;
    internal event Action? RestartBonjourRequested;
    internal event Action<string>? BannerActionRequested;
    internal event Action? DismissBannerRequested;
    internal event Action? IgnoreVpnRequested;
    internal event Action? EnablePinRequested;
    internal event Action<string>? RemoteCommandRequested;
    internal event Action<int>? VolumeChanged;
    internal event Action? DisconnectRequested;

    internal void SetCoverImage(ImageSource? source)
    {
        CoverImage.Source = source;
        CoverBackdropImage.Source = source;
    }

    internal void SetTrack(string title, string artist, string album)
    {
        TrackTitleText.Text = title;
        TrackArtistText.Text = artist;
        TrackArtistText.Visibility = artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        TrackAlbumText.Text = album;
        TrackAlbumText.Visibility = album.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void UpdateAudioProgress(AudioProgressState? progress)
    {
        if (progress is not AudioProgressState p)
        {
            AudioProgressPanel.Visibility = Visibility.Collapsed;
            return;
        }
        AudioProgressBar.Value = p.Ratio;
        AudioElapsedText.Text = AudioProgressHelper.FormatTime(p.ElapsedSeconds);
        AudioDurationText.Text = AudioProgressHelper.FormatTime(p.DurationSeconds);
        AudioProgressPanel.Visibility = Visibility.Visible;
    }

    internal void UpdateAudioLevel(float level)
    {
        AudioLevelMeter.Value = Math.Clamp(level, 0f, 1f);
    }

    internal void SetVolume(int volume)
    {
        suppressEvents = true;
        AudioVolumeSlider.Value = volume;
        AudioVolumeText.Text = $"{volume}%";
        suppressEvents = false;
    }

    internal void SetBonjourButtonEnabled(bool enabled) => RestartBonjourButton.IsEnabled = enabled;

    internal void SetBannerActionEnabled(bool enabled) => BannerActionButton.IsEnabled = enabled;

    internal void SetLoopAnimationsAllowed(bool allowed)
    {
        loopAllowed = allowed;
        SyncPulseAnimation();
        SyncAudioPulseAnimation();
    }

    internal void PlayEntranceAnimation()
    {
        UiAnimations.AnimateStaggerIn(new UIElement[] { Tile1, Tile2, Tile3, Tile4, Tile5, Tile6 }, stepMs: 26, fromY: 7, durationMs: 185);
        if (StepsSection.Visibility == Visibility.Visible)
        {
            UiAnimations.AnimateStaggerIn(new UIElement[] { StepCard1, StepCard2, StepCard3 }, stepMs: 32, fromY: 8, durationMs: 200);
        }
    }

    internal void UpdateState(
        string receiverName,
        DiagnosticSnapshot diagnostics,
        Settings settings,
        ApStats stats,
        int serverState,
        bool starting,
        bool unavailable,
        int serverError,
        bool connected,
        string connectedName,
        bool senderPaused,
        bool disconnectNotice,
        bool receptionPaused,
        int volume,
        IReadOnlyList<DeviceRecord> recentDevices,
        string? dismissedBannerKey,
        out string currentBannerKey)
    {
        bool running = serverState == Native.ServerRunning;
        bool isPausedState = receptionPaused || serverState == Native.ServerPaused;
        bool audioOnly = connected && stats.AudioStreamRate > 0;
        wantAudioPulse = audioOnly;
        SyncAudioPulseAnimation();

        // 落ち着いたステータスバナー（状態と受信機名を 1 か所に集約）
        HeroReceiverChipText.Text = receiverName;
        if (connected && senderPaused)
        {
            SetHeroState("SystemFillColorCautionBrush", "\uE769",
                "ミラーリングを一時停止中",
                "端末のロックを解除して再開すると映像が戻ります",
                pulse: true);
        }
        else if (connected && receptionPaused)
        {
            SetHeroState("SystemFillColorCautionBrush", "\uEC15",
                "切断後に受付を停止",
                "現在の接続は維持されます",
                pulse: false);
        }
        else if (connected)
        {
            SetHeroState("SystemFillColorSuccessBrush", "\uEC15",
                connectedName.Length > 0 ? $"{connectedName} と接続中" : "接続中",
                audioOnly ? "AirPlay スピーカーとして音声を受信中" : "画面ミラーリングを受信中",
                pulse: false);
        }
        else if (disconnectNotice)
        {
            SetHeroState("AccentFillColorDefaultBrush", "\uE72C",
                connectedName.Length > 0 ? $"{connectedName} を切断しました" : "接続が終了しました",
                "次の接続を待機中",
                pulse: false);
        }
        else if (isPausedState)
        {
            SetHeroState("TextFillColorTertiaryBrush", "\uE769",
                "受付を停止中",
                "下の「接続の受付」をオンにすると再開します",
                pulse: false);
        }
        else if (running)
        {
            SetHeroState("AccentFillColorDefaultBrush", "\uEC15",
                "受信待機中",
                $"iPhone / iPad の「画面ミラーリング」から「{receiverName}」を選択",
                pulse: true);
        }
        else if (starting)
        {
            SetHeroState("SystemFillColorCautionBrush", "\uE916",
                "起動中",
                "Bonjour にこの PC を登録しています",
                pulse: true);
        }
        else
        {
            string errDetail = serverError switch
            {
                Native.ServerErrorBonjour => "Bonjour サービスが応答していません",
                Native.ServerErrorPortInUse => "ポート 5001 / 7001 が他のアプリで使用中",
                _ => "受信サービスの起動に失敗しました",
            };
            SetHeroState("SystemFillColorCriticalBrush", "\uE711",
                "待ち受けを開始できません",
                errDetail,
                pulse: false);
        }

        // オーディオ専用カード
        AudioCard.Visibility = audioOnly ? Visibility.Visible : Visibility.Collapsed;
        if (audioOnly)
        {
            AudioHeaderText.Text = connectedName.Length > 0
                ? $"{connectedName} から再生中" : "AirPlay スピーカー再生中";
            AudioVolumeText.Text = $"{volume}%";
            RemoteControls.Visibility = stats.RemoteControl != 0 ? Visibility.Visible : Visibility.Collapsed;
            SenderVolumeText.Text = $"{(connectedName.Length > 0 ? connectedName : "デバイス")} の音量  {MainWindow.Percent(stats.SenderVolume)}%";
        }

        // タイル 1: 接続の受付（ON=アクセントブルーで受付中 / OFF=停止中）
        suppressEvents = true;
        ReceptionAcceptToggle.IsChecked = !receptionPaused;
        suppressEvents = false;

        if (connected)
        {
            SetBadge(Tile1Badge, Tile1BadgeGlyph, "SystemFillColorSuccessBrush", "\uE73E");
            Tile1StatusText.Text = receptionPaused ? "現在の接続終了後に停止" : "新規接続を受け付けます";
        }
        else if (isPausedState)
        {
            SetBadge(Tile1Badge, Tile1BadgeGlyph, "TextFillColorTertiaryBrush", "\uE769");
            Tile1StatusText.Text = "受付を停止しています";
        }
        else if (running)
        {
            SetBadge(Tile1Badge, Tile1BadgeGlyph, "SystemFillColorSuccessBrush", "\uE73E");
            Tile1StatusText.Text = "新規接続を受け付けます";
        }
        else if (starting)
        {
            SetBadge(Tile1Badge, Tile1BadgeGlyph, "SystemFillColorCautionBrush", "\uE916");
            Tile1StatusText.Text = "サービスを起動中";
        }
        else
        {
            SetBadge(Tile1Badge, Tile1BadgeGlyph, "SystemFillColorCriticalBrush", "\uE711");
            Tile1StatusText.Text = "待ち受け停止中";
        }

        // タイル 2: Wi-Fi / 有線 LAN & ローカル IP
        NetworkSnapshot net = diagnostics.Network;
        string miniSsid = "Wi-Fi";
        switch (net.ConnectionKind)
        {
            case NetworkConnectionKind.WiFi:
                NetworkKindIcon.Text = "\uE701";
                NetworkKindLabel.Text = "接続中の Wi-Fi";
                NetworkNameText.Text = !string.IsNullOrWhiteSpace(net.WifiSsid)
                    ? net.WifiSsid
                    : !string.IsNullOrWhiteSpace(net.ProfileName)
                        ? net.ProfileName : "Wi-Fi（名称取得不可）";
                miniSsid = !string.IsNullOrWhiteSpace(net.WifiSsid) ? net.WifiSsid : "Wi-Fi";
                SetBadge(Tile2Badge, Tile2BadgeGlyph, "SystemFillColorSuccessBrush", "\uE73E");
                Step1Title.Text = "同じ Wi-Fi に接続";
                Step1Detail.Text = "iPhone / iPad を同じ Wi-Fi に接続";
                break;

            case NetworkConnectionKind.Ethernet:
                NetworkKindIcon.Text = "\uE839";
                NetworkKindLabel.Text = "有線 LAN";
                NetworkNameText.Text = !string.IsNullOrWhiteSpace(net.ProfileName)
                    ? net.ProfileName : "イーサネット";
                miniSsid = "有線 LAN";
                SetBadge(Tile2Badge, Tile2BadgeGlyph, "SystemFillColorSuccessBrush", "\uE73E");
                Step1Title.Text = "同じルーターの Wi-Fi に接続";
                Step1Detail.Text = "同じルーターの Wi-Fi に接続";
                break;

            case NetworkConnectionKind.Other:
                NetworkKindIcon.Text = "\uE774";
                NetworkKindLabel.Text = "接続中のネットワーク";
                NetworkNameText.Text = !string.IsNullOrWhiteSpace(net.ProfileName)
                    ? net.ProfileName : (net.InterfaceName ?? "接続中");
                SetBadge(Tile2Badge, Tile2BadgeGlyph, "SystemFillColorSuccessBrush", "\uE73E");
                Step1Title.Text = "同じネットワークに接続";
                Step1Detail.Text = "同じネットワークに接続";
                break;

            default:
                NetworkKindIcon.Text = "\uE7BA";
                NetworkKindLabel.Text = "ネットワーク未接続";
                NetworkNameText.Text = "未接続";
                SetBadge(Tile2Badge, Tile2BadgeGlyph, "SystemFillColorCautionBrush", "\uE7BA");
                break;
        }
        LocalIpButton.Visibility = !string.IsNullOrWhiteSpace(net.LocalIpv4Address)
            ? Visibility.Visible : Visibility.Collapsed;
        LocalIpText.Text = net.LocalIpv4Address ?? "";
        LocationPrivacyHint.Visibility =
            net.ConnectionKind == NetworkConnectionKind.WiFi && net.SsidRestrictedByLocationPrivacy
                ? Visibility.Visible : Visibility.Collapsed;

        // タイル 3: Apple Bonjour
        if (diagnostics.BonjourOk)
        {
            SetBadge(Tile3Badge, Tile3BadgeGlyph, "SystemFillColorSuccessBrush", "\uE73E");
            Tile3StatusText.Text = "稼働中";
        }
        else if (diagnostics.BonjourStatus == Native.BonjourMissing)
        {
            SetBadge(Tile3Badge, Tile3BadgeGlyph, "SystemFillColorCriticalBrush", "\uE711");
            Tile3StatusText.Text = "未インストール";
        }
        else
        {
            SetBadge(Tile3Badge, Tile3BadgeGlyph, "SystemFillColorCriticalBrush", "\uE711");
            Tile3StatusText.Text = "停止中・要確認";
        }

        // タイル 4: ファイアウォールとネットワーク
        if (!diagnostics.FirewallOk)
        {
            SetBadge(Tile4Badge, Tile4BadgeGlyph, "SystemFillColorCautionBrush", "\uE7BA");
            Tile4StatusText.Text = diagnostics.FirewallStatus == FirewallStatus.BlockedByRule
                ? "ブロック規則あり"
                : $"{AppBranding.ExecutableName} が未許可";
        }
        else if (diagnostics.IsPublicInfoOnly)
        {
            SetBadge(Tile4Badge, Tile4BadgeGlyph, "AccentFillColorDefaultBrush", "\uE946");
            Tile4StatusText.Text = "パブリック接続（許可済み）";
        }
        else if (diagnostics.NetworkIsPublic)
        {
            SetBadge(Tile4Badge, Tile4BadgeGlyph, "SystemFillColorCautionBrush", "\uE7BA");
            Tile4StatusText.Text = "パブリック設定・要確認";
        }
        else
        {
            string cat = net.ProfileCategory == NetworkProfileCategory.Domain ? "ドメイン" : "プライベート";
            SetBadge(Tile4Badge, Tile4BadgeGlyph, "SystemFillColorSuccessBrush", "\uE73E");
            Tile4StatusText.Text = $"許可済み（{cat}）";
        }

        // タイル 5: VPN / 仮想ネットワーク
        if (diagnostics.VpnDetected)
        {
            SetBadge(Tile5Badge, Tile5BadgeGlyph, "SystemFillColorCautionBrush", "\uE7BA");
            Tile5StatusText.Text = $"有効: {string.Join("、", net.ActiveVpnAdapters)}";
        }
        else
        {
            SetBadge(Tile5Badge, Tile5BadgeGlyph, "SystemFillColorSuccessBrush", "\uE73E");
            Tile5StatusText.Text = settings.IgnoredVpnAdapters.Count > 0
                ? $"検出なし（無視 {settings.IgnoredVpnAdapters.Count} 件）"
                : "検出なし";
        }

        // タイル 6: 最近接続した端末
        if (connected && connectedName.Length > 0)
        {
            Tile6StatusText.Text = $"接続中: {connectedName}";
        }
        else if (recentDevices.Count > 0)
        {
            DeviceRecord latest = recentDevices[0];
            Tile6StatusText.Text = $"{latest.DisplayName}\n最終 {latest.LastConnectedUtc.LocalDateTime:MM/dd HH:mm}（全 {recentDevices.Count} 台）";
        }
        else
        {
            Tile6StatusText.Text = "まだ履歴がありません";
        }

        Step1MiniSsidText.Text = miniSsid;
        Step3MiniNameText.Text = receiverName;
        Step3Detail.Text = $"「{receiverName}」をタップ";
        StepsSection.Visibility = !connected ? Visibility.Visible : Visibility.Collapsed;
        TroubleshootExpander.Visibility = !connected ? Visibility.Visible : Visibility.Collapsed;

        // トラブルシューティング状態
        if (diagnostics.VpnDetected)
        {
            TsVpnStatus.Text = $"VPN（{string.Join("、", net.ActiveVpnAdapters)}）が有効です";
            TsVpnStatus.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
            TsIgnoreVpnButton.Visibility = Visibility.Visible;
        }
        else
        {
            TsVpnStatus.Text = settings.IgnoredVpnAdapters.Count > 0
                ? $"警告対象なし（無視中: {string.Join("、", settings.IgnoredVpnAdapters)}）"
                : "VPN は検出されていません";
            TsVpnStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            TsIgnoreVpnButton.Visibility = Visibility.Collapsed;
        }

        if (settings.RequirePin)
        {
            TsPinStatus.Text = "常に PIN を要求（オン）";
            TsEnablePinButton.Visibility = Visibility.Collapsed;
        }
        else if (settings.OnDemandPin)
        {
            TsPinStatus.Text = "オンデマンド PIN 有効（要求時のみ表示）";
            TsEnablePinButton.Visibility = Visibility.Visible;
        }
        else
        {
            TsPinStatus.Text = "管理端末（MDM）はオンデマンド PIN または常時 PIN を有効化";
            TsEnablePinButton.Visibility = Visibility.Visible;
        }

        TsFirewallStatus.Text = diagnostics.FirewallStatus switch
        {
            FirewallStatus.Allowed when !diagnostics.NetworkIsPublic => "受信許可済み・ネットワーク種別良好",
            FirewallStatus.Allowed when diagnostics.NetworkIsPublic => "パブリック接続（受信許可済み）",
            FirewallStatus.PublicNetwork => "ネットワークがパブリック設定",
            FirewallStatus.Blocked => $"{AppBranding.ExecutableName} の許可ルール未登録",
            FirewallStatus.BlockedByRule => $"{AppBranding.ExecutableName} をブロックする規則あり",
            _ => "環境チェックから状態を確認",
        };

        UpdateEnvironmentBanner(diagnostics, unavailable && !isPausedState, serverError, connected, disconnectNotice,
            dismissedBannerKey, out currentBannerKey);
    }

    private void SetHeroState(string brushKey, string glyph, string title, string detail, bool pulse)
    {
        HeroStatusDot.SetResourceReference(Shape.FillProperty, brushKey);
        HeroIconTint.SetResourceReference(Shape.FillProperty, brushKey);
        HeroIconGlyph.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        PulseRingOuter.SetResourceReference(Shape.StrokeProperty, brushKey);
        PulseRingInner.SetResourceReference(Shape.StrokeProperty, brushKey);
        HeroIconGlyph.Text = glyph;
        HeroStatusTitle.Text = title;
        HeroStatusDetail.Text = detail;
        wantPulse = pulse;
        SyncPulseAnimation();
    }

    private void SyncPulseAnimation()
    {
        bool shouldRun = wantPulse && loopAllowed && UiAnimations.Enabled;
        if (shouldRun == pulseRunning)
        {
            return;
        }
        pulseRunning = shouldRun;
        if (shouldRun)
        {
            DoubleAnimation innerScale = new(0.86, 1.22, TimeSpan.FromSeconds(2.0))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            DoubleAnimation innerFade = new(0.28, 0.0, TimeSpan.FromSeconds(2.0))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            DoubleAnimation outerScale = new(0.82, 1.32, TimeSpan.FromSeconds(2.0))
            {
                BeginTime = TimeSpan.FromMilliseconds(600),
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            DoubleAnimation outerFade = new(0.20, 0.0, TimeSpan.FromSeconds(2.0))
            {
                BeginTime = TimeSpan.FromMilliseconds(600),
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            PulseScaleInner.BeginAnimation(ScaleTransform.ScaleXProperty, innerScale);
            PulseScaleInner.BeginAnimation(ScaleTransform.ScaleYProperty, innerScale);
            PulseRingInner.BeginAnimation(OpacityProperty, innerFade);
            PulseScaleOuter.BeginAnimation(ScaleTransform.ScaleXProperty, outerScale);
            PulseScaleOuter.BeginAnimation(ScaleTransform.ScaleYProperty, outerScale);
            PulseRingOuter.BeginAnimation(OpacityProperty, outerFade);
        }
        else
        {
            PulseScaleInner.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            PulseScaleInner.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            PulseRingInner.BeginAnimation(OpacityProperty, null);
            PulseScaleOuter.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            PulseScaleOuter.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            PulseRingOuter.BeginAnimation(OpacityProperty, null);
            PulseRingInner.Opacity = 0;
            PulseRingOuter.Opacity = 0;
        }
    }

    private void SyncAudioPulseAnimation()
    {
        bool shouldRun = wantAudioPulse && loopAllowed && UiAnimations.Enabled;
        if (shouldRun == audioPulseRunning)
        {
            return;
        }
        audioPulseRunning = shouldRun;
        if (shouldRun)
        {
            DoubleAnimation pulse = new(1.0, 0.35, TimeSpan.FromSeconds(1.1))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            AudioPulseDot.BeginAnimation(OpacityProperty, pulse);
        }
        else
        {
            AudioPulseDot.BeginAnimation(OpacityProperty, null);
            AudioPulseDot.Opacity = 1.0;
        }
    }

    private void UpdateEnvironmentBanner(
        DiagnosticSnapshot diagnostics,
        bool unavailable,
        int serverError,
        bool connected,
        bool disconnectNotice,
        string? dismissedBannerKey,
        out string currentBannerKey)
    {
        if (connected || disconnectNotice)
        {
            currentBannerKey = "";
            EnvironmentBanner.Visibility = Visibility.Collapsed;
            return;
        }

        string netId = !string.IsNullOrWhiteSpace(diagnostics.Network.WifiSsid)
            ? diagnostics.Network.WifiSsid
            : (diagnostics.Network.ProfileName ?? "none");
        BannerSecondaryButton.Visibility = Visibility.Collapsed;

        string tag;
        string borderBrushKey = "SystemFillColorCautionBrush";
        string iconGlyph = "\uE7BA";
        string iconBrushKey = "SystemFillColorCautionBrush";

        if (unavailable && serverError == Native.ServerErrorBonjour)
        {
            tag = "bonjour";
            borderBrushKey = iconBrushKey = "SystemFillColorCriticalBrush";
            iconGlyph = "\uEA39";
            BannerTitle.Text = "Bonjour サービスが応答していません";
            BannerDetail.Text = "再起動すると改善する場合があります";
            BannerActionButton.Content = "Bonjour を再起動";
            BannerActionButton.Visibility = Visibility.Visible;
        }
        else if (diagnostics.FirewallStatus == FirewallStatus.BlockedByRule)
        {
            tag = "firewall_repair";
            BannerTitle.Text = $"ファイアウォールが {AppBranding.ExecutableName} をブロック中";
            BannerDetail.Text = "ブロック規則を解除して受信を許可してください";
            BannerActionButton.Content = "ブロック解除して許可";
            BannerActionButton.Visibility = Visibility.Visible;
        }
        else if (diagnostics.FirewallStatus == FirewallStatus.Blocked)
        {
            tag = "firewall_allow";
            BannerTitle.Text = $"ファイアウォール許可が未設定（{AppBranding.ExecutableName}）";
            BannerDetail.Text = "プライベートネットワークでの受信を許可してください";
            BannerActionButton.Content = "通信を許可";
            BannerActionButton.Visibility = Visibility.Visible;
        }
        else if (diagnostics.VpnDetected)
        {
            tag = "vpn";
            string names = string.Join("、", diagnostics.Network.ActiveVpnAdapters);
            BannerTitle.Text = $"VPN が有効です（{names}）";
            BannerDetail.Text = "PC が表示されない場合は一時オフにしてください";
            BannerActionButton.Content = "VPN 設定";
            BannerActionButton.Visibility = Visibility.Visible;
            BannerSecondaryButton.Visibility = Visibility.Visible;
        }
        else if (diagnostics.IsPublicInfoOnly)
        {
            tag = "set_private_info";
            borderBrushKey = iconBrushKey = "AccentFillColorDefaultBrush";
            iconGlyph = "\uE946";
            BannerTitle.Text = "パブリック接続（許可済み）";
            BannerDetail.Text = "接続できない場合のみ、信頼できるネットワークでプライベートへ変更";
            BannerActionButton.Content = "プライベートに変更";
            BannerActionButton.Visibility = diagnostics.Network.InterfaceIndex.HasValue
                ? Visibility.Visible : Visibility.Collapsed;
        }
        else if (diagnostics.NetworkIsPublic)
        {
            tag = "set_private";
            BannerTitle.Text = "ネットワークがパブリック設定です";
            BannerDetail.Text = "信頼できるネットワークではプライベートへ変更してください";
            BannerActionButton.Content = "プライベートに変更";
            BannerActionButton.Visibility = diagnostics.Network.InterfaceIndex.HasValue
                ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            currentBannerKey = "";
            EnvironmentBanner.Visibility = Visibility.Collapsed;
            return;
        }

        currentBannerKey = $"{tag}|{netId}";
        if (dismissedBannerKey == currentBannerKey)
        {
            EnvironmentBanner.Visibility = Visibility.Collapsed;
            return;
        }

        BannerActionButton.Tag = tag == "set_private_info" ? "set_private" : tag;
        EnvironmentBanner.SetResourceReference(Border.BorderBrushProperty, borderBrushKey);
        BannerIcon.Text = iconGlyph;
        BannerIcon.SetResourceReference(TextBlock.ForegroundProperty, iconBrushKey);
        EnvironmentBanner.Visibility = Visibility.Visible;
    }

    private static void SetBadge(Border badge, TextBlock glyph, string brushKey, string icon)
    {
        badge.SetResourceReference(Border.BackgroundProperty, brushKey);
        glyph.Text = icon;
    }

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double w = e.NewSize.Width;
        TileGrid.Columns = w >= 760 ? 3 : w >= 480 ? 2 : 1;
        StepsGrid.Columns = w >= 740 ? 3 : 1;
    }

    private void CopyWifi_Click(object sender, RoutedEventArgs e)
    {
        string text = NetworkNameText.Text;
        if (!string.IsNullOrWhiteSpace(text) && text != "未接続")
        {
            CopyWithFeedback(text, $"「{text}」をコピーしました");
        }
    }

    private void CopyIp_Click(object sender, RoutedEventArgs e)
    {
        string ip = LocalIpText.Text;
        if (!string.IsNullOrWhiteSpace(ip))
        {
            CopyWithFeedback(ip, $"IP アドレス {ip} をコピーしました");
        }
    }

    private void CopyWithFeedback(string value, string message)
    {
        try
        {
            Clipboard.SetText(value);
            CopyFeedbackText.Text = message;
            CopyFeedbackText.Visibility = Visibility.Visible;
            copyFeedbackTimer.Stop();
            copyFeedbackTimer.Start();
        }
        catch (Exception e)
        {
            App.LogError("clipboard", e);
        }
    }

    private void ReceptionAccept_Click(object sender, RoutedEventArgs e)
    {
        if (!suppressEvents)
        {
            // ON = 受付中 (paused=false) / OFF = 一時停止 (paused=true)
            ReceptionPauseToggled?.Invoke(ReceptionAcceptToggle.IsChecked != true);
        }
    }

    private void OpenDiagnostics_Click(object sender, RoutedEventArgs e) => OpenDiagnosticsRequested?.Invoke();

    private void OpenHistory_Click(object sender, RoutedEventArgs e) => OpenHistoryRequested?.Invoke();

    private void RestartReceiver_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        UiAnimations.SpinIcon(QuickRestartIcon, 360, 420);
        RestartReceiverRequested?.Invoke();
        QuickRestartButton.IsEnabled = false;
        QuickRestartText.Text = "再起動しました";
        restartFeedbackTimer.Stop();
        restartFeedbackTimer.Start();
    }

    private void RestartBonjour_Click(object sender, RoutedEventArgs e) => RestartBonjourRequested?.Invoke();

    private void BannerAction_Click(object sender, RoutedEventArgs e)
    {
        if (BannerActionButton.Tag is string action)
        {
            BannerActionRequested?.Invoke(action);
        }
    }

    private void DismissBanner_Click(object sender, RoutedEventArgs e) => DismissBannerRequested?.Invoke();

    private void OpenVpnSettings_Click(object sender, RoutedEventArgs e) => App.OpenExternal("ms-settings:network-vpn");

    private void IgnoreVpn_Click(object sender, RoutedEventArgs e) => IgnoreVpnRequested?.Invoke();

    private void EnablePin_Click(object sender, RoutedEventArgs e) => EnablePinRequested?.Invoke();

    private void RemoteCommand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string command })
        {
            RemoteCommandRequested?.Invoke(command);
        }
    }

    private void AudioVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!suppressEvents)
        {
            VolumeChanged?.Invoke((int)Math.Round(AudioVolumeSlider.Value));
        }
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e) => DisconnectRequested?.Invoke();
}
