using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Mirra;

// The example is local to the tooltip. It never posts input to the video host.
internal sealed class GestureGuide : Border
{
    readonly GestureScene scene;
    internal string AimKey { set => scene.AimKey = value; }
    internal GestureScene Scene => scene;

    internal GestureGuide(GameCommand command, string title, string help)
    {
        Width = 320;
        Padding = new Thickness(14);
        CornerRadius = new CornerRadius(17);
        SetResourceReference(BackgroundProperty,"Surface");
        var column = new StackPanel();
        Child = column;
        var heading = new DockPanel { Margin = new Thickness(1,0,1,11) };
        column.Children.Add(heading);
        bool slow = command is GameCommand.DoubleTap or GameCommand.Repeat or GameCommand.Burst;
        var badge = new Border {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8,3,8,3), VerticalAlignment = VerticalAlignment.Center,
            Child = Text(slow ? "Chậm 4×" : "Minh họa", 11, "Blue", FontWeights.SemiBold)
        };
        badge.SetResourceReference(BackgroundProperty,"EditBackground");
        DockPanel.SetDock(badge, Dock.Right);
        heading.Children.Add(badge);
        heading.Children.Add(Text(title, 17, "Ink", FontWeights.SemiBold));
        scene = new GestureScene(command);
        column.Children.Add(scene);
        var caption = Text(help, 13, "Muted", FontWeights.Normal);
        caption.TextWrapping = TextWrapping.Wrap;
        caption.Margin = new Thickness(2,10,2,0);
        caption.LineHeight = 19;
        column.Children.Add(caption);
    }

    static TextBlock Text(string value, double size, string color, FontWeight weight)
    {
        var text = new TextBlock {
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontWeight = weight,
            Text = value, FontSize = size,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, color);
        return text;
    }

    internal void Play() => scene.Play();
    internal void Stop() => scene.Stop();
}

internal sealed class GestureScene : FrameworkElement
{
    internal const double Seconds = 3.6;
    internal string AimKey { get; set; } = "Alt trái";
    readonly GameCommand mode;
    internal static readonly DependencyProperty TimeProperty = DependencyProperty.Register(
        "Time", typeof(double), typeof(GestureScene),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly Brush White = Brushes.White, Mint = Ink(0x5DF2D3), Blue = Ink(0x766CFF),
        Line = Ink(0x495A91), Soft = Ink(0xC4CCF4), Slate = Ink(0x293965), Dark = Ink(0x101936);
    static readonly LinearGradientBrush Sky = new(Color.FromRgb(28,34,77), Color.FromRgb(21,45,78), 20);
    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"),
        FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    internal static SolidColorBrush Ink(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb>>16), (byte)(rgb>>8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    internal GestureScene(GameCommand command)
    {
        mode = command;
        Width = 292;
        Height = 140;
        IsHitTestVisible = false;
    }

    internal void Play()
    {
        if (!SystemParameters.ClientAreaAnimation) {
            SetValue(TimeProperty, mode == GameCommand.ReleaseTap ? 2.08 : 1.14);
            return;
        }
        var loop = new DoubleAnimation(0, Seconds, TimeSpan.FromSeconds(Seconds)) {
            RepeatBehavior = RepeatBehavior.Forever
        };
        Timeline.SetDesiredFrameRate(loop, 30);
        BeginAnimation(TimeProperty, loop);
    }

    internal void Stop()
    {
        BeginAnimation(TimeProperty, null);
        ClearValue(TimeProperty);
    }

    static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double t = (double)GetValue(TimeProperty);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string text, double x, double y, double size, Brush color) {
            var line = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                                         Face, size, color, dpi);
            dc.DrawText(line, new Point(x - line.Width / 2, y - line.Height / 2));
        }
        void Box(double x, double y, double w, double h, double r, Brush fill, Brush? edge = null) =>
            dc.DrawRoundedRectangle(fill, edge == null ? null : new Pen(edge,1), new Rect(x,y,w,h), r,r);
        void Circle(double x, double y, double r, Brush? fill, Brush? edge = null, double weight = 1) =>
            dc.DrawEllipse(fill, edge == null ? null : new Pen(edge,weight), new Point(x,y),r,r);
        void Stroke(double x, double y, double x2, double y2, Brush color, double weight = 1.5) =>
            dc.DrawLine(new Pen(color,weight) { StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round },
                        new Point(x,y),new Point(x2,y2));
        void Key(string key, double x, double y, double w, double h, bool pressed) {
            Box(x-w/2,y-h/2+4,w,h,7,Dark);
            double depth = pressed ? 3 : 0;
            Box(x-w/2,y-h/2+depth,w,h,7,pressed ? Blue : Slate,pressed ? White : Line);
            Label(key,x,y+depth,key.Length>6 ? 11 : h>30 ? 17 : 12,White);
        }
        void Ripple(double x, double y, double start) {
            double age = (t-start)/.55;
            if (age < 0 || age >= 1) return;
            dc.PushOpacity(1-age);
            Circle(x,y,10+age*20,null,Mint,2);
            dc.Pop();
        }

        Box(0,0,292,140,12,Sky);
        Label("Thao tác",63,17,11,Soft);
        Label("Màn hình",218,17,11,Soft);
        Stroke(121,65,143,65,Soft);
        Stroke(137,59,143,65,Soft);
        Stroke(137,71,143,65,Soft);
        Box(157,30,121,71,11,Dark,Line);
        for (int row=0; row<5; ++row)
            for (int col=0; col<9; ++col) Circle(170+col*12,41+row*12,1,Slate);
        const double cx = 218, cy = 65;
        string input, result;
        if (mode is GameCommand.Macro or GameCommand.Script) {
            Key("G",63,64,48,42,t is >= .3 and < .6);
            Ripple(180,53,.4);
            Ripple(217,78,1.1);
            double x = 192+64*Ease((t-1.85)/.8);
            Stroke(192,63,x,63,Mint,3);
            Circle(x,63,5,Mint);
            input = "Bấm G";
            result = t < .4 ? "Sẵn sàng" : t < 1.85 ? "Chạm 2 điểm" : t < 2.65 ? "Vuốt" : "Hoàn tất";
        } else if (mode == GameCommand.Joystick) {
            bool up = t is >= .5 and < 1.95, right = t is >= 1.25 and < 2.75;
            Key("W",63,46,26,25,up);
            Key("A",32,78,26,25,false);
            Key("S",63,78,26,25,false);
            Key("D",94,78,26,25,right);
            double x = Ease((t-1.25)/.2) - Ease((t-2.75)/.2);
            double y = Ease((t-.5)/.2) - Ease((t-1.95)/.2);
            double length = Math.Max(1,Math.Sqrt(x*x+y*y));
            Circle(cx,cy,27,Slate,Line,1.5);
            Circle(cx,cy,16,null,Line);
            Circle(cx+17*x/length,cy-17*y/length,9,Mint,White,1.5);
            input = up ? right ? "Giữ W + D" : "Giữ W" : right ? "Giữ D" : "WASD";
            result = up ? right ? "Đi chéo" : "Đi tới" : right ? "Sang phải" : "Đứng yên";
        } else if (mode == GameCommand.Aim) {
            bool active = t is >= .45 and < 2.85;
            double shift = Ease((t-.85)/1.55);
            Key(string.IsNullOrEmpty(AimKey) ? "Alt trái" : AimKey,63,43,84,24,
                t is >= .45 and < .72 or >= 2.85 and < 3.12);
            double mouse = 43+40*shift;
            Stroke(39,81,87,81,Line);
            Box(mouse-10,66,20,28,9,active ? Blue : Slate,Soft);
            Stroke(mouse,71,mouse,76,White,2);
            dc.PushClip(new RectangleGeometry(new Rect(160,32,115,66),9,9));
            for (int i=0;i<7;i++) {
                double x = 146+i*29-40*shift;
                double h = 15+(i*11)%27;
                Box(x,99-h,24,h,3,Slate);
                Stroke(x+5,104-h,x+12,104-h,Line,2);
            }
            Circle(258-40*shift,cy,7,Blue,White);
            dc.Pop();
            Brush reticle = active ? Mint : Soft;
            Circle(cx,cy,17,null,reticle,1.5);
            Stroke(cx-22,cy,cx-11,cy,reticle);
            Stroke(cx+11,cy,cx+22,cy,reticle);
            Stroke(cx,cy-22,cx,cy-11,reticle);
            Stroke(cx,cy+11,cx,cy+22,reticle);
            input = active ? "Rê chuột" : t < .45 ? "Bấm phím xoay" : "Bấm lần nữa";
            result = active ? "Xoay góc nhìn" : "Chuột tự do";
        } else if (mode == GameCommand.Camera) {
            bool moving = t is >= .6 and < 2;
            Key("→",63,63,48,42,moving);
            double x = 184+68*Ease((t-.6)/1.4);
            Stroke(184,cy,x,cy,Mint,3);
            Circle(x,cy,8,Mint,White,1.5);
            input = moving ? "Giữ mũi tên" : "Phím phải";
            result = moving ? "Xoay góc nhìn" : "Đứng yên";
        } else if (mode is GameCommand.MouseLeft or GameCommand.MouseRight) {
            bool left = mode == GameCommand.MouseLeft;
            bool down = t is >= .6 and < 2;
            Box(44,38,38,51,16,Slate,Soft);
            Box(left ? 47 : 65,41,14,20,6,down ? Blue : Soft);
            Circle(cx,cy,18,Slate,down ? Mint : Line,2);
            Circle(cx,cy,down ? 11 : 5,down ? Mint : Soft);
            input = left ? "Chuột trái" : "Chuột phải";
            result = down ? "Đang giữ" : "Sẵn sàng";
        } else {
            bool hold = mode is GameCommand.Add or GameCommand.ReleaseTap or GameCommand.Repeat;
            bool second = mode == GameCommand.ToggleHold && t is >= 2.45 and < 2.75;
            bool pressed = (t >= .6 && t < (hold ? 2.0 : .9)) || second;
            Key("E",63,63,48,42,pressed);
            input = t < .6 ? "Ví dụ · E" : pressed ? hold ? "Giữ phím" : second ? "Bấm lần 2" : "Bấm E" : "Đã thả phím";
            double start = mode == GameCommand.ReleaseTap ? 2 : .6;
            int taps = mode switch { GameCommand.DoubleTap => 2, GameCommand.Repeat => 4, GameCommand.Burst => 3, _ => 1 };
            int n = Math.Clamp((int)Math.Floor((t-start)/.44)+1,0,taps);
            double stop = mode switch {
                GameCommand.ToggleHold => 2.45, GameCommand.LongPress => 1.25,
                GameCommand.Add => 2, _ => start+(n-1)*.44+.17
            };
            bool touching = n > 0 && t < stop;
            for (int i=0; i<taps; ++i) Ripple(cx,cy,start+i*.44);
            Circle(cx,cy,18,Slate,touching ? Mint : Line,2);
            Circle(cx,cy,touching ? 11 : 5,touching ? Mint : Soft);
            result = n==0 ? mode == GameCommand.ReleaseTap ? "Chưa chạm" : "Sẵn sàng"
                : taps > 1 ? $"{n} lần chạm"
                : mode == GameCommand.ReleaseTap ? "Chạm khi thả"
                : !touching ? "Đã nhả" : mode == GameCommand.LongPress ? "Giữ 650 ms"
                : mode == GameCommand.ToggleHold ? "Đang khóa giữ" : "Đang chạm";
        }
        Label(input,63,116,12,White);
        Label(result,cx,116,12,Mint);
        Box(14,131,264,2,1,Line);
        Box(14,131,264*t/Seconds,2,1,Mint);
    }
}
