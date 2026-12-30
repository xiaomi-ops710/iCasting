using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AirPlayServer;

// ToggleSwitch のスライド・マイクロストレッチ・トラック色遷移、および ModernExpander の開閉アニメーションを付与する。
// SystemParameters.ClientAreaAnimation が false の場合は即座に切り替える。
// ControlTemplate 内の Transform はシール時に凍結されるため、必ずコード側で非凍結インスタンスを確保する。
internal static class ToggleSwitchBehavior
{
    public static readonly DependencyProperty EnableToggleAnimationProperty =
        DependencyProperty.RegisterAttached(
            "EnableToggleAnimation",
            typeof(bool),
            typeof(ToggleSwitchBehavior),
            new PropertyMetadata(false, OnEnableToggleAnimationChanged));

    public static bool GetEnableToggleAnimation(DependencyObject obj) => (bool)obj.GetValue(EnableToggleAnimationProperty);
    public static void SetEnableToggleAnimation(DependencyObject obj, bool value) => obj.SetValue(EnableToggleAnimationProperty, value);

    public static readonly DependencyProperty EnableExpanderAnimationProperty =
        DependencyProperty.RegisterAttached(
            "EnableExpanderAnimation",
            typeof(bool),
            typeof(ToggleSwitchBehavior),
            new PropertyMetadata(false, OnEnableExpanderAnimationChanged));

    public static bool GetEnableExpanderAnimation(DependencyObject obj) => (bool)obj.GetValue(EnableExpanderAnimationProperty);
    public static void SetEnableExpanderAnimation(DependencyObject obj, bool value) => obj.SetValue(EnableExpanderAnimationProperty, value);

    private static readonly DependencyProperty ExpanderGenProperty =
        DependencyProperty.RegisterAttached("ExpanderGen", typeof(int), typeof(ToggleSwitchBehavior), new PropertyMetadata(0));

    private static void OnEnableToggleAnimationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not CheckBox cb)
        {
            return;
        }
        cb.Loaded -= Toggle_Loaded;
        cb.IsVisibleChanged -= Toggle_IsVisibleChanged;
        cb.Checked -= Toggle_StateChanged;
        cb.Unchecked -= Toggle_StateChanged;
        if ((bool)e.NewValue)
        {
            cb.Loaded += Toggle_Loaded;
            cb.IsVisibleChanged += Toggle_IsVisibleChanged;
            cb.Checked += Toggle_StateChanged;
            cb.Unchecked += Toggle_StateChanged;
            if (cb.IsLoaded)
            {
                ApplyToggleVisual(cb, animate: false);
            }
        }
    }

    private static void Toggle_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox cb)
        {
            ApplyToggleVisual(cb, animate: false);
        }
    }

    private static void Toggle_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is CheckBox cb && cb.IsLoaded && cb.IsVisible)
        {
            ApplyToggleVisual(cb, animate: false);
        }
    }

    private static void Toggle_StateChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox cb || !cb.IsInitialized || !cb.IsLoaded)
        {
            return;
        }
        ApplyToggleVisual(cb, animate: cb.IsVisible && UiAnimations.Enabled);
    }

    private static void ApplyToggleVisual(CheckBox cb, bool animate)
    {
        if (cb.Template == null)
        {
            return;
        }
        cb.ApplyTemplate();
        Border? trackOn = cb.Template.FindName("TrackOn", cb) as Border;
        Border? knob = cb.Template.FindName("Knob", cb) as Border;
        if (trackOn == null || knob == null)
        {
            return;
        }

        EnsureToggleTransforms(knob, out ScaleTransform scale, out TranslateTransform translate);

        bool isOn = cb.IsChecked == true;
        double targetX = isOn ? 20.0 : 0.0;
        double targetOpacity = isOn ? 1.0 : 0.0;

        if (!animate)
        {
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            trackOn.BeginAnimation(UIElement.OpacityProperty, null);
            translate.X = targetX;
            scale.ScaleX = 1.0;
            trackOn.Opacity = targetOpacity;
            return;
        }

        CubicEase easeOut = new() { EasingMode = EasingMode.EaseOut };
        DoubleAnimation slide = new(targetX, TimeSpan.FromMilliseconds(170)) { EasingFunction = easeOut };
        DoubleAnimation fade = new(targetOpacity, TimeSpan.FromMilliseconds(160)) { EasingFunction = easeOut };
        DoubleAnimationUsingKeyFrames stretch = new() { Duration = TimeSpan.FromMilliseconds(200) };
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromPercent(0.0)));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.30, KeyTime.FromPercent(0.38), easeOut));
        stretch.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromPercent(1.0), new CubicEase { EasingMode = EasingMode.EaseInOut }));

        translate.BeginAnimation(TranslateTransform.XProperty, slide);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, stretch);
        trackOn.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static void EnsureToggleTransforms(Border knob, out ScaleTransform scale, out TranslateTransform translate)
    {
        if (knob.RenderTransform is TransformGroup { IsFrozen: false } group &&
            group.Children.Count >= 2 &&
            group.Children[0] is ScaleTransform { IsFrozen: false } existingScale &&
            group.Children[1] is TranslateTransform { IsFrozen: false } existingTranslate)
        {
            scale = existingScale;
            translate = existingTranslate;
            return;
        }

        scale = new ScaleTransform(1.0, 1.0);
        translate = new TranslateTransform(0.0, 0.0);
        TransformGroup created = new();
        created.Children.Add(scale);
        created.Children.Add(translate);
        knob.RenderTransformOrigin = new Point(0.5, 0.5);
        knob.RenderTransform = created;
    }

    private static void OnEnableExpanderAnimationChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Expander exp)
        {
            return;
        }
        exp.Loaded -= Expander_Loaded;
        exp.Expanded -= Expander_Expanded;
        exp.Collapsed -= Expander_Collapsed;
        if ((bool)e.NewValue)
        {
            exp.Loaded += Expander_Loaded;
            exp.Expanded += Expander_Expanded;
            exp.Collapsed += Expander_Collapsed;
            if (exp.IsLoaded)
            {
                SyncExpanderVisual(exp);
            }
        }
    }

    private static void Expander_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Expander exp)
        {
            SyncExpanderVisual(exp);
        }
    }

    private static void SyncExpanderVisual(Expander exp)
    {
        if (exp.Template == null)
        {
            return;
        }
        exp.ApplyTemplate();
        if (exp.Template.FindName("ContentHost", exp) is Border host)
        {
            TranslateTransform tt = EnsureTranslate(host);
            tt.BeginAnimation(TranslateTransform.YProperty, null);
            host.BeginAnimation(UIElement.OpacityProperty, null);
            bool open = exp.IsExpanded;
            host.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            host.Opacity = open ? 1.0 : 0.0;
            tt.Y = 0;
        }
    }

    private static void Expander_Expanded(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander exp || !exp.IsInitialized || !exp.IsLoaded || exp.Template == null)
        {
            return;
        }
        exp.SetValue(ExpanderGenProperty, (int)exp.GetValue(ExpanderGenProperty) + 1);
        exp.ApplyTemplate();
        if (exp.Template.FindName("ContentHost", exp) is not Border host)
        {
            return;
        }
        TranslateTransform tt = EnsureTranslate(host);
        host.Visibility = Visibility.Visible;
        if (!UiAnimations.Enabled)
        {
            tt.BeginAnimation(TranslateTransform.YProperty, null);
            host.BeginAnimation(UIElement.OpacityProperty, null);
            tt.Y = 0;
            host.Opacity = 1.0;
            return;
        }
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        host.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6.0, 0.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
    }

    private static void Expander_Collapsed(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander exp || !exp.IsInitialized || !exp.IsLoaded || exp.Template == null)
        {
            return;
        }
        int gen = (int)exp.GetValue(ExpanderGenProperty) + 1;
        exp.SetValue(ExpanderGenProperty, gen);
        exp.ApplyTemplate();
        if (exp.Template.FindName("ContentHost", exp) is not Border host)
        {
            return;
        }
        TranslateTransform tt = EnsureTranslate(host);
        if (!UiAnimations.Enabled || host.Visibility != Visibility.Visible)
        {
            tt.BeginAnimation(TranslateTransform.YProperty, null);
            host.BeginAnimation(UIElement.OpacityProperty, null);
            host.Visibility = Visibility.Collapsed;
            host.Opacity = 0.0;
            tt.Y = 0;
            return;
        }
        CubicEase ease = new() { EasingMode = EasingMode.EaseIn };
        DoubleAnimation fade = new(0.0, TimeSpan.FromMilliseconds(125)) { EasingFunction = ease };
        DoubleAnimation slide = new(-5.0, TimeSpan.FromMilliseconds(125)) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            if ((int)exp.GetValue(ExpanderGenProperty) == gen && !exp.IsExpanded)
            {
                host.Visibility = Visibility.Collapsed;
            }
        };
        host.BeginAnimation(UIElement.OpacityProperty, fade);
        tt.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private static TranslateTransform EnsureTranslate(UIElement el)
    {
        if (el.RenderTransform is TranslateTransform { IsFrozen: false } tt)
        {
            return tt;
        }
        TranslateTransform created = new();
        el.RenderTransform = created;
        return created;
    }
}
