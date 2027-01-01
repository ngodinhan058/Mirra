using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Mirra;

public partial class MainWindow
{
    bool mirroredLayout;
    bool compactPlayer => mirroredLayout && !Game.Editing;
    double? narrowWidth;
    int editorTransition;
    bool closingEditor;

    void StartPlayerLayout(bool mirror)
    {
        mirroredLayout = mirror;
        Game.Visibility = mirror ? Visibility.Visible : Visibility.Collapsed;
        narrowWidth = null;
        PlayerTitle.Visibility = mirror ? Visibility.Visible : Visibility.Collapsed;
        OtgHeader.Visibility = OtgFooter.Visibility = mirror ? Visibility.Collapsed : Visibility.Visible;
        Controls.Margin = mirror ? new Thickness(0) : new Thickness(12,0,0,0);
        Controls.CornerRadius = new CornerRadius(mirror ? 0 : 20);
        Controls.BorderThickness = mirror ? new Thickness(0,1,0,1) : new Thickness(1);
        Header.Margin = mirror ? new Thickness(12,0,8,0) : new Thickness(34,0,12,0);
        BrandName.FontSize = mirror ? 18 : 25;
        Logo.Width = Logo.Height = mirror ? 28 : 36;
        Logo.CornerRadius = new CornerRadius(mirror ? 9 : 11);
        Logo.Padding = new Thickness(mirror ? 4 : 0);
        var chrome = WindowChrome.GetWindowChrome(this);
        if (chrome != null) chrome.CaptionHeight = mirror ? 42 : 64;
        LayoutPlayer();
        SyncRail();
    }

    void LayoutPlayer(bool animateEditor = false)
    {
        ++editorTransition;
        bool reversing = closingEditor;
        closingEditor = false;
        Controls.IsHitTestVisible = true;
        if (!animateEditor) Motion.ResetSlide(Controls);
        Header.Visibility = fullscreen ? Visibility.Collapsed : Visibility.Visible;
        TitleRow.Height = new GridLength(fullscreen ? 0 : mirroredLayout ? 50 : 70);
        Player.Margin = fullscreen ? new Thickness(0) :
            mirroredLayout ? new Thickness(8,0,8,8) : new Thickness(24,4,24,24);
        Stage.Padding = fullscreen ? new Thickness(0) : mirroredLayout ?
            new Thickness(5) : new Thickness(8);
        Stage.CornerRadius = fullscreen ? new CornerRadius(0) : mirroredLayout ?
            new CornerRadius(12,0,0,12) : new CornerRadius(16);
        Rail.Visibility = !fullscreen && mirroredLayout ? Visibility.Visible : Visibility.Collapsed;
        Controls.Visibility = fullscreen || compactPlayer ? Visibility.Collapsed : Visibility.Visible;
        if (animateEditor && Game.Editing && !fullscreen && mirroredLayout)
            Motion.SlideEditor(Controls, opening: true, reverse: reversing);

        // A portrait window may need more room while the 300 px editor is open.
        if (mirroredLayout && !compactPlayer && WindowState == WindowState.Normal &&
            ActualWidth > 0 && ActualWidth < 680) narrowWidth ??= ActualWidth;
        MinWidth = !mirroredLayout ? 870 : compactPlayer ? 448 : 680;
        if (compactPlayer && narrowWidth is double width && !fullscreen) {
            if (WindowState == WindowState.Normal && ActualWidth <= 681) Width = width;
            narrowWidth = null;
        }
        if (videoReady && !stopping) {
            Dispatcher.InvokeAsync(Video.FitVideo, DispatcherPriority.Loaded);
            Dispatcher.InvokeAsync(FocusGame, DispatcherPriority.Input);
        }
    }

    void EditorChanged()
    {
        if (fullscreen && Game.Editing) ToggleFullscreen();
        Game.Profile.IsDropDownOpen = false;
        if (!Game.Editing && mirroredLayout && Motion.Enabled(Controls)) {
            int version = ++editorTransition;
            closingEditor = true;
            Controls.IsHitTestVisible = false;
            FocusGame();
            Motion.SlideEditor(Controls, opening: false, reverse: false, finished: () => {
                if (version == editorTransition && !Game.Editing) LayoutPlayer();
            });
            return;
        }
        if (Game.Editing) Game.PanelScroll.ScrollToTop();
        LayoutPlayer(animateEditor: Game.Editing);
    }

    void RailCommand(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button ||
            !Enum.TryParse<GameCommand>(button.CommandParameter as string,out var command)) return;
        if (command == GameCommand.Edit && Game.Editing) {
            Game.PanelScroll.ScrollToTop();
            FocusGame();
            return;
        }
        Game.Send?.Invoke(command,1);
    }

    void SyncRail()
    {
        static void Highlight(Button button, bool on)
        {
            if ((button.Tag as string == "On") == on) return;
            button.Tag = on ? "On" : null;
            if (button.Content is UIElement icon) Motion.Pulse(icon);
        }
        void Update(Button button, bool on, string name, string shortcut)
        {
            Highlight(button,on);
            button.ToolTip = (on ? "Tắt " : "Bật ") + name +
                (shortcut.Length == 0 ? "" : $"  ·  {shortcut}");
        }
        Update(RailHints,Game.Hints,"gợi ý phím",Game.Shortcut(8));
        Update(RailStretch,Game.Stretch,"lấp đầy khung",Game.Shortcut(7));
        Highlight(RailEdit,Game.Editing || Game.Mapping);
        RailEdit.ToolTip = Game.Editing ? "Về đầu bảng chỉnh phím" : "Chỉnh bố cục phím" +
            (Game.Shortcut(10).Length > 0 ? "  ·  F10" : "") +
            (string.IsNullOrEmpty(Game.Profile.Text) ? "" : "  ·  " + Game.Profile.Text);
        RailEdit.IsEnabled = true;
        if (Game.AppMode || !preview && sessionSerial != null) SyncApplicationRail();
    }
}
