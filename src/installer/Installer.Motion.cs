using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

internal sealed partial class Installer
{
    readonly Stopwatch shown = new Stopwatch();

    // One WPF scene composites the background, text and every button, including hover states.
    internal void StartMotion()
    {
        shown.Restart();
        var backdrop = (Canvas)Scene.FindName("Embers");
        Glow(backdrop, 118, 55, 161, 3.2);
        Glow(backdrop, 557, 52, 200, 2.3);
        Glow(backdrop, 184, 423, 230, 3.9);
        Glow(backdrop, 593, 409, 152, 2.8);
        var random = new Random(217);
        for (int i = 0; i < 32; ++i)
            Ember(backdrop, random, i % 2 == 0);

        Fade((UIElement)Scene.FindName("Brand"), 0, 620);
        Fade(dots, 320, 220);
        Fade(detail, 320, 220);
        for (int i = 0; i < dots.Children.Count; ++i)
        {
            var offset = new TranslateTransform();
            dots.Children[i].RenderTransform = offset;
            var bounce = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(i * 145),
                Duration = TimeSpan.FromMilliseconds(960),
                RepeatBehavior = RepeatBehavior.Forever };
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(
                -12, TimeSpan.FromMilliseconds(230), new SineEase { EasingMode = EasingMode.EaseInOut }));
            bounce.KeyFrames.Add(new EasingDoubleKeyFrame(
                0, TimeSpan.FromMilliseconds(460), new SineEase { EasingMode = EasingMode.EaseInOut }));
            offset.BeginAnimation(TranslateTransform.YProperty, bounce);
        }
    }

    static void Glow(Canvas layer, int x, int y, int radius, double seconds)
    {
        var glow = new Ellipse { Width = 2 * radius,
            Height = radius * 1.5,
            Fill =
                new RadialGradientBrush(Color.FromArgb(190, 255, 97, 15), Color.FromArgb(0, 255, 43, 16)) };
        Canvas.SetLeft(glow, x - radius);
        Canvas.SetTop(glow, y - radius * .75);
        layer.Children.Add(glow);
        var movement = new TranslateTransform();
        glow.RenderTransform = movement;
        var pulse = new DoubleAnimation(.04, .56, TimeSpan.FromSeconds(seconds)) { AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        glow.BeginAnimation(OpacityProperty, pulse);
        var drift = pulse.Clone();
        drift.From = -36;
        drift.To = 36;
        drift.Duration = TimeSpan.FromSeconds(seconds * 1.6);
        movement.BeginAnimation(TranslateTransform.XProperty, drift);
    }

    static void Ember(Canvas layer, Random random, bool left)
    {
        double size = 4 + random.NextDouble() * 7;
        var spark = new Ellipse { Width = size,
            Height = size,
            Fill =
                new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromRgb(255, 225, 141), 0),
                    new GradientStop(Color.FromArgb(150, 255, 112, 33), .32),
                    new GradientStop(Color.FromArgb(0, 255, 70, 18), 1) } } };
        Canvas.SetLeft(spark, (left ? 12 : 474) + random.Next(202));
        Canvas.SetTop(spark, random.Next(170, 492));
        layer.Children.Add(spark);
        var movement = new TranslateTransform();
        spark.RenderTransform = movement;
        var duration = TimeSpan.FromSeconds(4 + random.NextDouble() * 6);
        var start = TimeSpan.FromSeconds(-random.NextDouble() * duration.TotalSeconds);
        var rise = new DoubleAnimation(0, -random.Next(135, 320), duration) { BeginTime = start,
            RepeatBehavior = RepeatBehavior.Forever };
        movement.BeginAnimation(TranslateTransform.YProperty, rise);
        var drift = rise.Clone();
        drift.To = random.Next(-40, 40);
        drift.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
        movement.BeginAnimation(TranslateTransform.XProperty, drift);
        spark.BeginAnimation(OpacityProperty,
            new DoubleAnimationUsingKeyFrames { BeginTime = start,
                Duration = duration,
                RepeatBehavior = RepeatBehavior.Forever,
                KeyFrames = { new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)),
                    new LinearDoubleKeyFrame(.35 + random.NextDouble() * .6, KeyTime.FromPercent(.28)),
                    new LinearDoubleKeyFrame(.3, KeyTime.FromPercent(.68)),
                    new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)) } });
    }

    static void Fade(UIElement element, double delay, double duration)
    {
        element.Opacity = 0;
        element.BeginAnimation(OpacityProperty,
            new DoubleAnimation(
                0, 1, TimeSpan.FromMilliseconds(duration)) { BeginTime = TimeSpan.FromMilliseconds(delay),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
    }

    void RevealActions()
    {
        if (!shown.IsRunning)
            return;
        double delay = Math.Max(0, 350 - shown.Elapsed.TotalMilliseconds);
        Fade(actions, delay, 420);
        Fade(detail, delay + 70, 350);
        var offset = new TranslateTransform(0, 30);
        actions.RenderTransform = offset;
        actions.IsEnabled = false;
        var slide = new DoubleAnimation(
            30, 0, TimeSpan.FromMilliseconds(450)) { BeginTime = TimeSpan.FromMilliseconds(delay),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        slide.Completed += (s, e) => actions.IsEnabled = true;
        offset.BeginAnimation(TranslateTransform.YProperty, slide);
    }
}
