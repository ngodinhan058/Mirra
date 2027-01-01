using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Mirra;

// Animate only visuals. Layout, focus and the native video surface stay in place.
public static class Motion
{
    static readonly CubicEase Ease = new() { EasingMode = EasingMode.EaseOut };
#if DEBUG
    internal static Action<AnimationClock>? ClockStarted;
#endif

    internal static bool Enabled(UIElement view) => view.IsVisible && SystemParameters.ClientAreaAnimation;

    static void Animate(DependencyObject target, DependencyProperty property, double from,
                        double to, int ms, int delay = 0, Action? finished = null)
    {
        var animatable = (IAnimatable)target;
        if (ms == 0 || Math.Abs(from - to) < .0001) {
            animatable.BeginAnimation(property, null);
            finished?.Invoke();
            return;
        }
        // Hold the first value during a stagger, including the very first frame.
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero));
        if (delay > 0) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.FromMilliseconds(delay)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, TimeSpan.FromMilliseconds(delay + ms), Ease));
        var clock = animation.CreateClock();
        if (finished != null) clock.Completed += (_,_) => finished();
        animatable.ApplyAnimationClock(property, clock, HandoffBehavior.SnapshotAndReplace);
        // Apply the starting frame now, before WPF paints the updated base value.
        clock.Controller!.SeekAlignedToLastTick(TimeSpan.Zero, TimeSeekOrigin.BeginTime);
        // Start elapsed time on the next tick, even when the last render was long ago.
        clock.Controller.Begin();
#if DEBUG
        ClockStarted?.Invoke(clock);
#endif
    }

    // Retarget from the displayed value, even if another transition is still running.
    internal static void Change(UIElement owner, DependencyObject target, DependencyProperty property,
                                double value, int ms)
    {
        var current = (double)target.GetValue(property);
        // These private template visuals own the base value after FillBehavior.Stop.
        target.SetValue(property, value);
        Animate(target, property, current, value, Enabled(owner) ? ms : 0);
    }

    internal static void Enter(UIElement view, double y = 8, double x = 0, int ms = 180, int delay = 0)
    {
        if (!Enabled(view)) return;
        Animate(view, UIElement.OpacityProperty, 0, (double)view.GetAnimationBaseValue(UIElement.OpacityProperty), ms, delay);
        if (x == 0 && y == 0) return;
        var offset = Transform<TranslateTransform>(view);
        Animate(offset, TranslateTransform.XProperty, x, 0, ms, delay);
        Animate(offset, TranslateTransform.YProperty, y, 0, ms, delay);
    }

    internal static void OnShow(UIElement view, double y = 8, double x = 0, int ms = 180, int delay = 0)
    {
        view.IsVisibleChanged += (_, e) => {
            if ((bool)e.NewValue) Enter(view, y, x, ms, delay);
        };
    }

    // Only move the tools inside their reserved column. Never animate the HWND's width.
    internal static void SlideEditor(UIElement panel, bool opening, bool reverse, Action? finished = null)
    {
        var offset = Transform<TranslateTransform>(panel);
        double start = opening && !reverse ? 40 : offset.X;
        double opacity = opening && !reverse ? 0 : panel.Opacity;
        int duration = Enabled(panel) ? (opening ? 205 : 125) : 0;
        Animate(offset, TranslateTransform.XProperty, start, opening ? 0 : 40, duration);
        Animate(panel, UIElement.OpacityProperty, opacity, opening ? 1 : 0, duration, finished: finished);
    }

    internal static void ResetSlide(UIElement panel)
    {
        panel.BeginAnimation(UIElement.OpacityProperty, null);
        if (panel.RenderTransform is TranslateTransform offset && !offset.IsFrozen)
            offset.BeginAnimation(TranslateTransform.XProperty, null);
    }

    internal static void Pulse(UIElement icon)
    {
        if (!Enabled(icon)) return;
        icon.RenderTransformOrigin = new Point(.5,.5);
        var scale = Transform<ScaleTransform>(icon);
        Animate(scale, ScaleTransform.ScaleXProperty, .81, 1, 165);
        Animate(scale, ScaleTransform.ScaleYProperty, .81, 1, 165);
    }

    internal static void FadeOut(UIElement view, int ms, Action finished) =>
        Animate(view, UIElement.OpacityProperty, view.Opacity, 0,
            Enabled(view) ? ms : 0, finished: finished);

    static T Transform<T>(UIElement view) where T : Transform, new()
    {
        if (view.RenderTransform is T existing && !existing.IsFrozen) return existing;
        if (view.RenderTransform is TransformGroup group && group.Children.Count > 0 &&
            group.Children[^1] is T last && !last.IsFrozen) return last;
        var result = new T();
        var original = view.RenderTransform;
        view.RenderTransform = original.Value.IsIdentity ? result : new TransformGroup { Children = { original, result } };
        return result;
    }

    public static readonly DependencyProperty FadeProperty = Register("Fade", 1, (view, value) =>
        Change(view, view, UIElement.OpacityProperty, value, value == 0 ? 150 : 110));
    public static double GetFade(UIElement view) => (double)view.GetValue(FadeProperty);
    public static void SetFade(UIElement view, double value) => view.SetValue(FadeProperty, value);

    public static readonly DependencyProperty ZoomProperty = Register("Zoom", 1, (view, value) => {
        var scale = Transform<ScaleTransform>(view);
        int ms = value < scale.ScaleX ? 75 : 155;
        Change(view, scale, ScaleTransform.ScaleXProperty, value, ms);
        Change(view, scale, ScaleTransform.ScaleYProperty, value, ms);
    });
    public static double GetZoom(UIElement view) => (double)view.GetValue(ZoomProperty);
    public static void SetZoom(UIElement view, double value) => view.SetValue(ZoomProperty, value);

    public static readonly DependencyProperty SlideProperty = Register("Slide", 0, (view, value) =>
        Change(view, Transform<TranslateTransform>(view), TranslateTransform.XProperty, value, 165));
    public static double GetSlide(UIElement view) => (double)view.GetValue(SlideProperty);
    public static void SetSlide(UIElement view, double value) => view.SetValue(SlideProperty, value);

    public static readonly DependencyProperty TurnProperty = Register("Turn", 0, (view, value) =>
        Change(view, Transform<RotateTransform>(view), RotateTransform.AngleProperty, value, 175));
    public static double GetTurn(UIElement view) => (double)view.GetValue(TurnProperty);
    public static void SetTurn(UIElement view, double value) => view.SetValue(TurnProperty, value);

    static DependencyProperty Register(string name, double initial, Action<UIElement,double> update) =>
        DependencyProperty.RegisterAttached(name, typeof(double), typeof(Motion),
            new PropertyMetadata(initial, (d,e) => update((UIElement)d, (double)e.NewValue)));
}

// Keep the highlight in tab units so resizing during a slide preserves alignment.
public sealed class Segments : UniformGrid
{
    static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        "Position", typeof(double), typeof(Segments), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(
        "Highlight", typeof(Brush), typeof(Segments), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    internal double Position => (double)GetValue(PositionProperty);

    public Segments()
    {
        SetResourceReference(HighlightProperty, "Segment");
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_,e) => {
            if (e.OriginalSource is not RadioButton tab) return;
            int index = Children.IndexOf(tab);
            if (index >= 0) Motion.Change(this, this, PositionProperty, index, 190);
        }));
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Children.Count == 0) return;
        double width = ActualWidth / Children.Count;
        if (width <= 1 || ActualHeight <= 1) return;
        double left = width * Position;
        dc.DrawRoundedRectangle((Brush)GetValue(HighlightProperty), new Pen((Brush)FindResource("FieldLine"),1),
            new Rect(left + .5, .5, width - 1, ActualHeight - 1), 8, 8);
    }
}
