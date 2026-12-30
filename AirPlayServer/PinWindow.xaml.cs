using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace AirPlayServer;

public partial class PinWindow : Window
{
    private enum Stage
    {
        Asking,
        Approved,
        Settled,
    }

    private readonly string pin;
    private readonly bool hidePin;
    private Stage stage = Stage.Asking;
    private DispatcherTimer? privacyDelay;

    internal PinWindow(int generation, string remoteAddress, string pin, bool hidePin)
    {
        Generation = generation;
        this.pin = pin;
        this.hidePin = hidePin;
        InitializeComponent();
        UiAnimations.AttachDialogAnimations(this);
        RemoteText.Text = $"送信元アドレス: {remoteAddress}";
        Loaded += (_, _) => StartAskPulse();
        Win32.MessageBeep(Win32.MbIconAsterisk);
    }

    public int Generation { get; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.ApplyModernWindowFrame(new WindowInteropHelper(this).Handle, applyMica: true, forceDark: App.IsForcedDarkTheme);
    }

    private void StartAskPulse()
    {
        if (!UiAnimations.Enabled || stage != Stage.Asking)
        {
            return;
        }
        DoubleAnimation scale = new(0.82, 1.24, TimeSpan.FromSeconds(1.6))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        DoubleAnimation fade = new(0.55, 0.0, TimeSpan.FromSeconds(1.6))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        PinAskPulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        PinAskPulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
        PinAskPulseRing.BeginAnimation(OpacityProperty, fade);
    }

    private void StopAskPulse()
    {
        PinAskPulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        PinAskPulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        PinAskPulseRing.BeginAnimation(OpacityProperty, null);
        PinAskPulseRing.Opacity = 0;
    }

    private void RevealPin()
    {
        PinStatusText.Text = "iPhone / iPad / Mac に次の PIN を入力してください";
        PinText.Text = pin;
        if (!UiAnimations.Enabled)
        {
            return;
        }
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        PinText.Opacity = 0.0;
        PinTextScale.ScaleX = 0.90;
        PinTextScale.ScaleY = 0.90;
        PinText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        PinTextScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.90, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        PinTextScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.90, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    internal void CloseRetired()
    {
        if (stage != Stage.Settled)
        {
            stage = Stage.Settled;
            StopAskPulse();
            UiAnimations.SkipCloseAnimation(this);
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        StopAskPulse();
        privacyDelay?.Stop();
        PinWaitBar.IsIndeterminate = false;
        Stage closedIn = stage;
        stage = Stage.Settled;
        if (closedIn == Stage.Asking)
        {
            Native.PinAnswer(Generation, 0);
        }
        else if (closedIn == Stage.Approved)
        {
            Native.PinDismiss(Generation);
        }
        base.OnClosed(e);
    }

    private void Allow_Click(object sender, RoutedEventArgs e)
    {
        if (stage != Stage.Asking)
        {
            return;
        }
        StopAskPulse();
        if (hidePin &&
            !Win32.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, Win32.WdaExcludeFromCapture))
        {
            stage = Stage.Settled;
            Native.PinAnswer(Generation, 0);
            AskPanel.Visibility = Visibility.Collapsed;
            FailedPanel.Visibility = Visibility.Visible;
            return;
        }
        if (Native.PinAnswer(Generation, 1) == 0)
        {
            stage = Stage.Settled;
            Close();
            return;
        }
        stage = Stage.Approved;
        AskPanel.Visibility = Visibility.Collapsed;
        PinPanel.Visibility = Visibility.Visible;
        if (!hidePin)
        {
            RevealPin();
            return;
        }
        privacyDelay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        privacyDelay.Tick += (_, _) =>
        {
            privacyDelay.Stop();
            RevealPin();
        };
        privacyDelay.Start();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
