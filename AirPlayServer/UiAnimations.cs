using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AirPlayServer;

// OS の視覚効果設定（SystemParameters.ClientAreaAnimation）を尊重する軽量 Fluent アニメーションヘルパー。
// 注意: ネイティブ HWND（VideoHost / StreamHost）には絶対に使用しないこと。
internal static class UiAnimations
{
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    public static void AnimateWidth(FrameworkElement element, double toWidth, int ms = 180)
    {
        element.BeginAnimation(FrameworkElement.WidthProperty, null);
        if (!Enabled)
        {
            element.Width = toWidth;
            return;
        }
        DoubleAnimation anim = new(toWidth, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        element.BeginAnimation(FrameworkElement.WidthProperty, anim);
    }

    public static void AnimateOpacity(UIElement element, double toOpacity, int ms = 140, Action? completed = null)
    {
        element.BeginAnimation(UIElement.OpacityProperty, null);
        if (!Enabled)
        {
            element.Opacity = toOpacity;
            completed?.Invoke();
            return;
        }
        DoubleAnimation anim = new(toOpacity, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        if (completed != null)
        {
            anim.Completed += (_, _) => completed();
        }
        element.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    public static void AnimateSlideFadeIn(UIElement element, double fromY = 10, int ms = 190, int delayMs = 0)
    {
        TranslateTransform translate = EnsureTranslate(element);
        if (!Enabled)
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            element.BeginAnimation(UIElement.OpacityProperty, null);
            translate.Y = 0;
            element.Opacity = 1.0;
            return;
        }

        TimeSpan begin = TimeSpan.FromMilliseconds(delayMs);
        TimeSpan dur = TimeSpan.FromMilliseconds(ms);
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };

        translate.Y = fromY;
        element.Opacity = 0.0;

        DoubleAnimation slide = new(fromY, 0.0, dur) { BeginTime = begin, EasingFunction = ease };
        DoubleAnimation fade = new(0.0, 1.0, dur) { BeginTime = begin, EasingFunction = ease };
        translate.BeginAnimation(TranslateTransform.YProperty, slide);
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public static void AnimateHorizontalSlideFadeIn(UIElement element, double fromX = 24, int ms = 190)
    {
        TranslateTransform translate = EnsureTranslate(element);
        if (!Enabled)
        {
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            element.BeginAnimation(UIElement.OpacityProperty, null);
            translate.X = 0;
            element.Opacity = 1.0;
            return;
        }

        TimeSpan dur = TimeSpan.FromMilliseconds(ms);
        CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
        translate.X = fromX;
        element.Opacity = 0.0;

        DoubleAnimation slide = new(fromX, 0.0, dur) { EasingFunction = ease };
        DoubleAnimation fade = new(0.0, 1.0, dur) { EasingFunction = ease };
        translate.BeginAnimation(TranslateTransform.XProperty, slide);
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public static void AnimateStaggerIn(IEnumerable<UIElement> items, int stepMs = 30, double fromY = 8, int durationMs = 200)
    {
        int index = 0;
        foreach (UIElement item in items)
        {
            AnimateSlideFadeIn(item, fromY, durationMs, index * stepMs);
            index++;
        }
    }

    public static void AnimateIndicatorY(TranslateTransform transform, double toY, int ms = 200)
    {
        if (!Enabled)
        {
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            transform.Y = toY;
            return;
        }
        DoubleAnimation anim = new(toY, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        transform.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    public static void SpinIcon(UIElement icon, double deltaAngle = 360, int ms = 360)
    {
        if (!Enabled)
        {
            return;
        }
        RotateTransform rotate = EnsureRotate(icon);
        DoubleAnimation anim = new(0, deltaAngle, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        rotate.BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    public static void PopIcon(UIElement icon, double peakScale = 1.2, int ms = 220)
    {
        if (!Enabled)
        {
            return;
        }
        ScaleTransform scale = EnsureScale(icon);
        DoubleAnimationUsingKeyFrames anim = new()
        {
            Duration = TimeSpan.FromMilliseconds(ms),
        };
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromPercent(0.0)));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(peakScale, KeyTime.FromPercent(0.45),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromPercent(1.0),
            new CubicEase { EasingMode = EasingMode.EaseInOut }));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    public static void SweepIcon(UIElement icon, double angle = -40, int ms = 280)
    {
        if (!Enabled)
        {
            return;
        }
        RotateTransform rotate = EnsureRotate(icon);
        DoubleAnimationUsingKeyFrames anim = new()
        {
            Duration = TimeSpan.FromMilliseconds(ms),
        };
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromPercent(0.0)));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(angle, KeyTime.FromPercent(0.45),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromPercent(1.0),
            new CubicEase { EasingMode = EasingMode.EaseInOut }));
        rotate.BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    public static void SetSpinningLoop(UIElement icon, bool active)
    {
        RotateTransform rotate = EnsureRotate(icon);
        if (!active || !Enabled)
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
            rotate.Angle = 0;
            return;
        }
        DoubleAnimation anim = new(0, 360, TimeSpan.FromMilliseconds(950))
        {
            RepeatBehavior = RepeatBehavior.Forever,
        };
        rotate.BeginAnimation(RotateTransform.AngleProperty, anim);
    }

    private static readonly DependencyProperty DialogClosingDoneProperty =
        DependencyProperty.RegisterAttached("DialogClosingDone", typeof(bool), typeof(UiAnimations), new PropertyMetadata(false));

    private static readonly DependencyProperty DialogClosingRunningProperty =
        DependencyProperty.RegisterAttached("DialogClosingRunning", typeof(bool), typeof(UiAnimations), new PropertyMetadata(false));

    // モーダルダイアログの表示／クローズ時に、ルートコンテンツへの軽いフェード＋スケールを付与する。
    // AllowsTransparency は使用しない。
    public static void AttachDialogAnimations(Window window)
    {
        window.Loaded += (_, _) =>
        {
            if (!Enabled || window.Content is not FrameworkElement root)
            {
                return;
            }
            ScaleTransform scale = EnsureScale(root);
            CubicEase ease = new() { EasingMode = EasingMode.EaseOut };
            root.Opacity = 0.0;
            scale.ScaleX = 0.97;
            scale.ScaleY = 0.97;
            root.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        };

        window.Closing += (_, e) =>
        {
            if (e.Cancel || !Enabled || !window.IsLoaded ||
                (bool)window.GetValue(DialogClosingDoneProperty) ||
                window.Content is not FrameworkElement root)
            {
                return;
            }
            if ((bool)window.GetValue(DialogClosingRunningProperty))
            {
                e.Cancel = true;
                return;
            }
            e.Cancel = true;
            window.SetValue(DialogClosingRunningProperty, true);
            root.IsHitTestVisible = false;

            ScaleTransform scale = EnsureScale(root);
            CubicEase ease = new() { EasingMode = EasingMode.EaseIn };
            DoubleAnimation fade = new(0.0, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
            DoubleAnimation shrink = new(0.97, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease };
            fade.Completed += (_, _) =>
            {
                window.SetValue(DialogClosingDoneProperty, true);
                try
                {
                    window.Close();
                }
                catch (InvalidOperationException)
                {
                }
            };
            root.BeginAnimation(UIElement.OpacityProperty, fade);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        };
    }

    public static void SkipCloseAnimation(Window window)
    {
        window.SetValue(DialogClosingDoneProperty, true);
    }

    private static TranslateTransform EnsureTranslate(UIElement element)
    {
        if (element.RenderTransform is TranslateTransform { IsFrozen: false } existing)
        {
            return existing;
        }
        TranslateTransform transform = new();
        element.RenderTransform = transform;
        return transform;
    }

    private static RotateTransform EnsureRotate(UIElement element)
    {
        if (element is FrameworkElement fe)
        {
            fe.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        if (element.RenderTransform is RotateTransform { IsFrozen: false } existing)
        {
            return existing;
        }
        RotateTransform transform = new();
        element.RenderTransform = transform;
        return transform;
    }

    private static ScaleTransform EnsureScale(UIElement element)
    {
        if (element is FrameworkElement fe)
        {
            fe.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        if (element.RenderTransform is ScaleTransform { IsFrozen: false } existing)
        {
            return existing;
        }
        ScaleTransform transform = new(1, 1);
        element.RenderTransform = transform;
        return transform;
    }
}
