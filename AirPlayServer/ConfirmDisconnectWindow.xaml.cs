using System;
using System.Windows;
using System.Windows.Interop;

namespace AirPlayServer;

internal enum DisconnectChoice
{
    Cancel,
    Disconnect,
    HideToTray,
}

public partial class ConfirmDisconnectWindow : Window
{
    internal ConfirmDisconnectWindow(string deviceName, bool allowMinimizeToTray)
    {
        InitializeComponent();
        UiAnimations.AttachDialogAnimations(this);
        string target = string.IsNullOrWhiteSpace(deviceName) ? "接続中のデバイス" : $"「{deviceName}」";
        TitleText.Text = $"{target}との接続を切断しますか？";
        if (allowMinimizeToTray)
        {
            HideToTrayButton.Visibility = Visibility.Visible;
            DetailText.Text = "ミラーリングを終了するか、接続を保ったまま通知領域（トレイ）に隠すかを選べます。";
        }
    }

    internal DisconnectChoice Choice { get; private set; } = DisconnectChoice.Cancel;
    internal bool DontAskAgain => DontAskAgainCheck.IsChecked == true;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.ApplyModernWindowFrame(new WindowInteropHelper(this).Handle, applyMica: true, forceDark: App.IsForcedDarkTheme);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        Choice = DisconnectChoice.Disconnect;
        Close();
    }

    private void HideToTray_Click(object sender, RoutedEventArgs e)
    {
        Choice = DisconnectChoice.HideToTray;
        Close();
    }
}
