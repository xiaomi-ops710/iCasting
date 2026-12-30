using System;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace AirPlayServer;

// Windows 11 OOBE（WinUI 3）風の 4 ステップ初回セットアップウィザード。
public partial class SetupWindow : Window
{
    private readonly Settings settings;
    private readonly string hostName;
    private readonly bool isStartupFlow;
    private readonly Action? onSettingsChanged;
    private int currentStep; // 0: ようこそ, 1: 環境チェック, 2: 初期設定, 3: 準備完了
    private bool suppressQuickEvents;

    internal SetupWindow(
        DiagnosticSnapshot initialSnapshot,
        Settings settings,
        string hostName,
        bool isStartupFlow,
        Action? onSettingsChanged = null)
    {
        this.settings = settings;
        this.hostName = hostName;
        this.isStartupFlow = isStartupFlow;
        this.onSettingsChanged = onSettingsChanged;

        InitializeComponent();
        UiAnimations.AttachDialogAnimations(this);

        Title = isStartupFlow
            ? $"{AppBranding.AppName} - 初回セットアップ"
            : $"{AppBranding.AppName} - セットアップガイド";
        WelcomeVersionText.Text = $"v{UpdateChecker.CurrentVersion}";

        DiagnosticsView.Initialize(
            initialSnapshot,
            settings,
            isStartupFlow,
            onSettingsChanged: () =>
            {
                LoadQuickSettings();
                onSettingsChanged?.Invoke();
            },
            onSnapshotUpdated: snapshot =>
            {
                UpdateReadySummary(snapshot);
                UpdateFooter();
            });

        LoadQuickSettings();
        UpdateReadySummary(initialSnapshot);

        // Bonjour 未導入で必須対応が必要な場合は環境チェック画面（Step 2）から開くか？
        // 初回体験として常にようこそ（Step 1）から開始し、分かりやすく案内する。
        ShowStep(0, animate: false, forward: true);
    }

    internal DiagnosticSnapshot LatestSnapshot => DiagnosticsView.LatestSnapshot!;
    public bool CanProceed { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.ApplyModernWindowFrame(
            new WindowInteropHelper(this).Handle, applyMica: true, forceDark: App.IsForcedDarkTheme);
    }

    private void LoadQuickSettings()
    {
        suppressQuickEvents = true;
        string defaultName = Settings.DefaultReceiverName(hostName);
        NameDescText.Text = $"空欄時は {defaultName} を使用（漢字・制御文字は不可）";
        NameBox.Text = settings.DeviceName;
        ThemeCombo.SelectedIndex = settings.AppTheme switch
        {
            "dark" => 1,
            "light" => 2,
            _ => 0,
        };
        OnDemandPinToggle.IsChecked = settings.OnDemandPin;
        RequirePinToggle.IsChecked = settings.RequirePin;
        AutoStartToggle.IsChecked = Settings.QueryAutoStart();
        MinimizeOnCloseToggle.IsChecked = settings.MinimizeOnClose;
        UpdateCheckToggle.IsChecked = settings.CheckForUpdates;
        suppressQuickEvents = false;
    }

    private void UpdateReadySummary(DiagnosticSnapshot snapshot)
    {
        string receiverName = settings.ReceiverName(hostName);
        ReadyReceiverText.Text = receiverName;
        ReadyMiniNameText.Text = receiverName;
        ReadyStep3Detail.Text = $"「{receiverName}」をタップ";

        NetworkSnapshot net = snapshot.Network;
        switch (net.ConnectionKind)
        {
            case NetworkConnectionKind.WiFi:
                ReadyNetIcon.Text = "\uE701";
                ReadyNetLabel.Text = "接続中の Wi-Fi";
                ReadyNetName.Text = !string.IsNullOrWhiteSpace(net.WifiSsid)
                    ? net.WifiSsid
                    : (!string.IsNullOrWhiteSpace(net.ProfileName) ? net.ProfileName : "Wi-Fi（名称取得不可）");
                ReadyMiniSsidText.Text = !string.IsNullOrWhiteSpace(net.WifiSsid) ? net.WifiSsid : "Wi-Fi";
                ReadyStep1Detail.Text = "iPhone / iPad を同じ Wi-Fi に接続";
                break;
            case NetworkConnectionKind.Ethernet:
                ReadyNetIcon.Text = "\uE839";
                ReadyNetLabel.Text = "有線 LAN";
                ReadyNetName.Text = !string.IsNullOrWhiteSpace(net.ProfileName) ? net.ProfileName : "イーサネット";
                ReadyMiniSsidText.Text = "有線 LAN";
                ReadyStep1Detail.Text = "同じルーターの Wi-Fi に接続";
                break;
            case NetworkConnectionKind.Other:
                ReadyNetIcon.Text = "\uE774";
                ReadyNetLabel.Text = "接続中のネットワーク";
                ReadyNetName.Text = !string.IsNullOrWhiteSpace(net.ProfileName) ? net.ProfileName : (net.InterfaceName ?? "接続中");
                ReadyMiniSsidText.Text = "LAN";
                ReadyStep1Detail.Text = "同じネットワークに接続";
                break;
            default:
                ReadyNetIcon.Text = "\uE7BA";
                ReadyNetLabel.Text = "ネットワーク未接続";
                ReadyNetName.Text = "未接続";
                ReadyMiniSsidText.Text = "Wi-Fi";
                ReadyStep1Detail.Text = "PC と端末を同じ Wi-Fi に接続";
                break;
        }
    }

    private void ShowStep(int step, bool animate, bool forward)
    {
        currentStep = Math.Clamp(step, 0, 3);
        Step1Panel.Visibility = currentStep == 0 ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = currentStep == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = currentStep == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step4Panel.Visibility = currentStep == 3 ? Visibility.Visible : Visibility.Collapsed;

        WizardProgressBar.Value = currentStep + 1;
        UpdateStepIndicators();
        if (currentStep == 3)
        {
            UpdateReadySummary(LatestSnapshot);
        }
        UpdateFooter();

        if (animate)
        {
            UIElement target = currentStep switch
            {
                0 => Step1Panel,
                1 => Step2Panel,
                2 => Step3Panel,
                _ => Step4Panel,
            };
            UiAnimations.AnimateHorizontalSlideFadeIn(target, fromX: forward ? 24 : -24, ms: 185);
        }
    }

    private void UpdateStepIndicators()
    {
        Border[] dots = [StepDot1, StepDot2, StepDot3, StepDot4];
        TextBlock[] dotTexts = [StepDotText1, StepDotText2, StepDotText3, StepDotText4];
        TextBlock[] labels = [StepLabel1, StepLabel2, StepLabel3, StepLabel4];

        for (int i = 0; i < 4; i++)
        {
            if (i < currentStep)
            {
                dots[i].SetResourceReference(Border.BackgroundProperty, "SystemFillColorSuccessBrush");
                dotTexts[i].Text = "\uE73E";
                dotTexts[i].SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
                dotTexts[i].SetResourceReference(TextBlock.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
                labels[i].FontWeight = FontWeights.Normal;
                labels[i].SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            }
            else if (i == currentStep)
            {
                dots[i].SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
                dotTexts[i].Text = (i + 1).ToString();
                dotTexts[i].SetResourceReference(TextBlock.FontFamilyProperty, "AppFont");
                dotTexts[i].SetResourceReference(TextBlock.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
                labels[i].FontWeight = FontWeights.SemiBold;
                labels[i].SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            }
            else
            {
                dots[i].SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
                dotTexts[i].Text = (i + 1).ToString();
                dotTexts[i].SetResourceReference(TextBlock.FontFamilyProperty, "AppFont");
                dotTexts[i].SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
                labels[i].FontWeight = FontWeights.Normal;
                labels[i].SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
            }
        }
    }

    private void UpdateFooter()
    {
        bool bonjourOk = LatestSnapshot.BonjourOk;
        BackButton.Visibility = currentStep > 0 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = currentStep == 3
            ? (isStartupFlow ? "iCasting を始める" : "閉じる")
            : "次へ";

        bool blockOnBonjour = isStartupFlow && currentStep == 1 && !bonjourOk;
        NextButton.IsEnabled = !blockOnBonjour;

        SkipButton.Visibility = isStartupFlow && currentStep == 1 && bonjourOk && LatestSnapshot.HasAnyIssue
            ? Visibility.Visible
            : Visibility.Collapsed;

        FooterHintText.Text = blockOnBonjour
            ? "続行するには Apple Bonjour の導入または起動を完了してください"
            : currentStep == 1 && bonjourOk && LatestSnapshot.IsPublicInfoOnly
                ? "パブリック接続でもファイアウォール許可済みならそのまま利用できます"
                : "";
    }

    private async void Window_Activated(object? sender, EventArgs e)
    {
        await DiagnosticsView.OnHostActivatedAsync();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        DiagnosticsView.CancelBonjourDownload();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (currentStep > 0)
        {
            ShowStep(currentStep - 1, animate: true, forward: false);
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (currentStep < 3)
        {
            ShowStep(currentStep + 1, animate: true, forward: true);
            return;
        }
        SaveAndFinish();
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (LatestSnapshot.BonjourOk)
        {
            ShowStep(2, animate: true, forward: true);
        }
    }

    private void SaveAndFinish()
    {
        settings.TrySave(out _);
        onSettingsChanged?.Invoke();
        CanProceed = !isStartupFlow || LatestSnapshot.BonjourOk;
        Close();
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressQuickEvents)
        {
            return;
        }
        string name = string.IsNullOrWhiteSpace(NameBox.Text) ? "" : NameBox.Text;
        string? problem = name.Length == 0 ? null
            : Encoding.UTF8.GetByteCount(name) > Native.NameMaxBytes
                ? $"長すぎます（UTF-8 で最大 {Native.NameMaxBytes} バイトまで）"
            : !Native.IsValidName(name)
                ? "漢字や制御文字は使用できません（英数字・ひらがな・カタカナが使用可能）"
            : null;
        NameHintText.Text = problem ?? "";
        NameHintText.Visibility = problem != null ? Visibility.Visible : Visibility.Collapsed;
        if (problem != null)
        {
            return;
        }
        settings.DeviceName = name;
        settings.TrySave(out _);
        onSettingsChanged?.Invoke();
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressQuickEvents || ThemeCombo.SelectedItem is not ComboBoxItem { Tag: string theme })
        {
            return;
        }
        settings.AppTheme = theme;
        App.ApplyAppTheme(theme);
        settings.TrySave(out _);
        onSettingsChanged?.Invoke();
    }

    private void QuickOption_Click(object sender, RoutedEventArgs e)
    {
        if (suppressQuickEvents)
        {
            return;
        }
        settings.OnDemandPin = OnDemandPinToggle.IsChecked == true;
        settings.RequirePin = RequirePinToggle.IsChecked == true;
        settings.MinimizeOnClose = MinimizeOnCloseToggle.IsChecked == true;
        settings.CheckForUpdates = UpdateCheckToggle.IsChecked == true;
        settings.TrySave(out _);
        onSettingsChanged?.Invoke();
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        if (suppressQuickEvents)
        {
            return;
        }
        Settings.ApplyAutoStart(AutoStartToggle.IsChecked == true);
        AutoStartToggle.IsChecked = Settings.QueryAutoStart();
    }
}
