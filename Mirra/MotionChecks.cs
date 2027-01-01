#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Mirra;

public partial class MainWindow
{
    // Use a real WPF presentation source for the animation clock, without starting a phone session.
    static void RunMotionChecks()
    {
        var app = new Application();
        var window = new MainWindow(true) {
            ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000
        };
        window.ContentRendered += window.CheckMotion;
        app.Run(window);
    }

    async void CheckMotion(object? sender, EventArgs e)
    {
        ContentRendered -= CheckMotion;
        Directory.CreateDirectory("build");
        const string log = "build/motion-checks.txt";
        File.WriteAllText(log, "");
        void Verify(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            File.AppendAllText(log, label + " OK\n");
        }
        try {
            await Task.Delay(520);
            Verify(Hero.Opacity == 1 && AutomationCard.Opacity == 1 && DisplayCard.RenderTransform.Value.IsIdentity, "Home");
            var thumb = (FrameworkElement)Audio.Template.FindName("Thumb", Audio);
            var track = (Border)Audio.Template.FindName("Active", Audio);
            var tabs = (Segments)Balanced.Parent;
            Verify(Audio.IsVisible && thumb.RenderTransform.Value.OffsetX == 17 && track.Opacity == 1 && tabs.Position == 1,
                   "Initial switch and quality");
            // Seek synchronously so the test does not depend on the monitor refresh rate or CPU load.
            var clocks = new List<AnimationClock>();
            Motion.ClockStarted = clocks.Add;
            Audio.IsChecked = false;
            Sharp.IsChecked = true;
            Motion.ClockStarted = null;
            if (SystemParameters.ClientAreaAnimation) {
                Verify(thumb.RenderTransform.Value.OffsetX == 17 && track.Opacity == 1 && tabs.Position == 1, "First frame");
                foreach (var clock in clocks)
                    clock.Controller!.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(55), TimeSeekOrigin.BeginTime);
                Verify(thumb.RenderTransform.Value.OffsetX is > 0 and < 17 && track.Opacity is > 0 and < 1 &&
                       tabs.Position is > 1 and < 2, "Switch and quality in motion");
            }
            await Task.Delay(340);
            Verify(thumb.RenderTransform.Value.OffsetX == 0 && track.Opacity == 0 && tabs.Position == 2, "Switch off");
            Audio.IsChecked = true;
            await Task.Delay(55);
            Audio.IsChecked = false;
            await Task.Delay(40);
            Audio.IsChecked = true;
            Light.IsChecked = true;
            await Task.Delay(310);
            Verify(thumb.RenderTransform.Value.OffsetX == 17 && track.Opacity == 1 && tabs.Position == 0, "Interrupted transitions");
            GuidePage(this, new());
            await Task.Delay(65);
            ClosePage(this, new());
            GuidePage(this, new());
            await Task.Delay(320);
            Verify(Shade.Opacity == 1 && DialogCard.Opacity == 1 && DialogCard.RenderTransform.Value.IsIdentity, "Dialog reopen");
            ClosePage(this, new());
            await Task.Delay(260);
            Verify(!Overlay.IsVisible && !Shade.IsHitTestVisible && Shade.Opacity == 0, "Dialog close");
            SettingsPage(this,new());
            DarkTheme.IsChecked = true;
            ChooseTheme(DarkTheme,new());
            await Task.Delay(300);
            Verify(((SolidColorBrush)DialogCard.Background).Color.R < 60,"Dark palette");
            LightTheme.IsChecked = true;
            ChooseTheme(LightTheme,new());
            await Task.Delay(50);
            DarkTheme.IsChecked = true;
            ChooseTheme(DarkTheme,new());
            await Task.Delay(300);
            Verify(((SolidColorBrush)DialogCard.Background).Color.R < 60, "Theme reversal");
            ClosePage(this,new());
            Home.Visibility = Visibility.Collapsed;
            Player.Visibility = Visibility.Visible;
            sessionSerial = "sample";
            StartPlayerLayout(true);
            Game.ApplyState("MIRRA_GAME 241 0 128 10 5 4C414C 5A5A5A 687372");
            UpdateLayout();
            var fullSize = Stage.RenderSize;
            var railPosition = RailFull.TranslatePoint(new Point(),Root);
            const string open = "MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372";
            const string closed = "MIRRA_GAME 241 0 128 10 5 4C414C 5A5A5A 687372";
            Game.ApplyState(open);
            UpdateLayout();
            var size = Stage.RenderSize;
            Verify(size.Width < fullSize.Width && RailFull.TranslatePoint(new Point(),Root) == railPosition, "Fixed toolbar");
            if (SystemParameters.ClientAreaAnimation)
                Verify(Controls.Opacity < 1 && Controls.RenderTransform.Value.OffsetX > 0, "Slide starts");
            await Task.Delay(330);
            Verify(Game.Editing && Controls.Opacity == 1 && Controls.RenderTransform.Value.IsIdentity &&
                   Game.Editor.Opacity == 1 && Game.Opacity == 1 &&
                   Game.RenderTransform.Value.IsIdentity, "Game editor");
            Verify(Stage.RenderSize == size && Stage.RenderTransform.Value.IsIdentity &&
                   Video.RenderTransform.Value.IsIdentity && Player.RenderTransform.Value.IsIdentity, "Video geometry");
            Game.ApplyState(closed);
            if (SystemParameters.ClientAreaAnimation)
                Verify(Controls.IsVisible && !Controls.IsHitTestVisible && Game.Editor.IsVisible, "Closing editor");
            await Task.Delay(45);
            Game.ApplyState(open);
            await Task.Delay(320);
            Verify(Controls.IsVisible && Controls.IsHitTestVisible && Controls.Opacity == 1 &&
                Controls.RenderTransform.Value.IsIdentity && Game.Editing, "Rapid F10 reversal");
            Game.ApplyState(closed);
            await Task.Delay(290);
            Verify(!Controls.IsVisible && Stage.RenderSize == fullSize && RailFull.TranslatePoint(new Point(),Root) == railPosition,
                "Restore video after close");
        } catch (Exception error) {
            File.AppendAllText(log, error.ToString());
            Environment.ExitCode = 1;
        } finally {
            Close();
        }
    }
}
#endif
