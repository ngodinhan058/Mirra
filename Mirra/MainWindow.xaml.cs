using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Shell;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Mirra;

public partial class Artwork : UserControl
{
    public Artwork()
    {
        InitializeComponent();
        Motion.OnShow(UsbIcon, y: 14, x: -6, ms: 285, delay: 75);
        Motion.OnShow(CastIcon, y: -12, x: 6, ms: 285, delay: 115);
    }
}

public partial class MainWindow : Window
{
    readonly Preferences prefs;
    readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly AutoOpen autoOpen = new();
    readonly Forms.NotifyIcon? trayIcon;
    EventWaitHandle? closingSignal;
    WindowState restoreState;
    int exitGuard;
    readonly bool preview;
    bool quitting, scanning, updating, installing;
    bool fullscreen, videoReady, stopping;
    WindowState previousState;
    WindowChrome? previousChrome;
    List<Device> devices = new();
    Device? phone;
    Process? session;
    AutomationStudio? studio;
    void OpenAutomation(object sender, RoutedEventArgs args)
    {
        if (studio == null) {
            studio = new AutomationStudio { Owner=this };
            studio.Closed += (_,_) => studio = null;
            studio.Attach(videoReady && !stopping ? sessionSerial : null);
            studio.Show();
        }
        if (studio.WindowState == WindowState.Minimized) studio.WindowState = WindowState.Normal;
        studio.Activate();
    }
    string? sessionSerial, scanError, sessionError;
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Package = "io.mirra.usb";
    const string Permission = "android.permission.WRITE_SECURE_SETTINGS";

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--test-automation")) {
            try {
                _ = new Application();
                Palette.Apply(false);
                AutomationStudio.Checks(args);
            } catch (Exception e) {
                File.WriteAllText("automation-error.txt",e.ToString());
                Environment.ExitCode=1;
            }
            return;
        }
#if DEBUG
        if (args.Contains("--preview-guides")) { PreviewGuides(); return; }
        if (args.Contains("--guide-videos")) { ExportGuideVideos(); return; }
        if (args.Contains("--test-motion")) { RunMotionChecks(); return; }
        if (args.Contains("--test-input")) { RunInputChecks(); return; }
        if (args.Contains("--test-apps")) { RunAppChecks(); return; }
        if (args.Contains("--test-close")) { RunCloseChecks(); return; }
        if (args.Contains("--test-exit")) { RunExitChecks(args[1]); return; }
        if (args.Contains("--test-player")) { RunPlayerChecks(); return; }
        if (args.Contains("--demo-player")) { RunPlayerDemo(); return; }
#endif
        bool test = args.Contains("--test");
        if (args.Contains("--quit")) {
            if (EventWaitHandle.TryOpenExisting(@"Local\Mirra-Quit",out var signal))
                using (signal) signal.Set();
            return;
        }
        using var mutex = new Mutex(true, test ? null : @"Local\Mirra-USB-Desktop", out bool first);
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, test ? null : @"Local\Mirra-Show");
        using var closing = new EventWaitHandle(false, EventResetMode.ManualReset, test ? null : @"Local\Mirra-Closing");
        if (!first) {
            // A quick relaunch must wait for the retiring player, not revive its window.
            try {
                if (!mutex.WaitOne(closing.WaitOne(0) ? 8000 : 0)) { activate.Set(); return; }
            } catch (AbandonedMutexException) { /* previous owner already exited */ }
        }
        closing.Reset();
        activate.Reset();
        // Bundled assemblies can still be loaded during WPF shutdown. Prevent
        // an in-place upgrade from replacing the executable during this run.
        using var runningImage = File.OpenHandle(Environment.ProcessPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = new MainWindow(test);
        app.MainWindow = window;
        if (test) { window.Test(); return; }
        window.closingSignal = closing;
        using var stop = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Mirra-Quit");
        var quitListener = ThreadPool.RegisterWaitForSingleObject(stop, (_,_) => {
            // A separate process can request exit even if drawing has stalled.
            window.ArmExitGuard();
            window.Dispatcher.InvokeAsync(() => window.Quit(window,new()));
        },null,-1,true);
        var listener = ThreadPool.RegisterWaitForSingleObject(activate, (_,_) => window.Dispatcher.BeginInvoke(window.Restore), null, -1, false);
        if (!args.Contains("--tray")) window.Show();
        if (args.Contains("--cast")) window.OpenCast(window,new());
        if (args.Contains("--wifi")) window.OpenWireless(window,new());
        if (args.Contains("--rescue")) window.OpenRescue(window,new());
#if DEBUG
        if (args.Contains("--test-stalled-ui")) {
            File.WriteAllText(Engine.Binary("stall-ready.txt"),Environment.ProcessId.ToString());
            Thread.Sleep(18000);
            return;
        }
#endif
        window.poll.Start();
        window.Dispatcher.InvokeAsync(async () => await window.Refresh());
        app.Run();
        listener.Unregister(null);
        quitListener.Unregister(null);
        mutex.ReleaseMutex();
    }

    MainWindow(bool test)
    {
        preview = test;
        prefs = test ? new() : Preferences.Load();
        Palette.Apply(prefs.DarkTheme);
        InitializeComponent();
        (prefs.DarkTheme ? DarkTheme : LightTheme).IsChecked = true;
        Motion.OnShow(Hero, y: 10, ms: 235);
        Motion.OnShow(DisplayCard, y: 13, ms: 235, delay: 40);
        Motion.OnShow(AutomationCard, y: 13, ms: 235, delay: 75);
        Motion.OnShow(Rail, y: 0, ms: 155);
        Motion.OnShow(PlayerTitle, y: -4, ms: 165);
        Motion.OnShow(OtgHeader, y: 5, ms: 150);
        Motion.OnShow(Picker, y: -4, ms: 140);
        Motion.OnShow(RescueStage, y: 0, ms: 165);
        Motion.OnShow(CastStage, y: 0, ms: 165);
        Motion.OnShow(DialogCard, y: 12, ms: 195);
        Motion.OnShow(Recovery, y: 6, ms: 160);
        Motion.OnShow(LoadingText);
        Video.Ready += VideoReady;
        Video.Fullscreen += ToggleFullscreen;
        Video.QuitRequested += () => Quit(this,new());
        Game.BindingChanged += () => Dispatcher.InvokeAsync(FocusGame, DispatcherPriority.Input);
        Activated += (_,_) => Dispatcher.InvokeAsync(FocusGame, DispatcherPriority.Input);
        PreviewKeyUp += (_,e) => ForwardGameKey(e, false);
        Game.Send = SendGame;
        Game.SequenceChanged += EditSequence;
        Game.VideoPosition = Video.PlacementAt;
        Game.FullscreenBindingChanged += mapped => RailFull.ToolTip = mapped ? "Toàn màn hình  ·  Ctrl+Shift+F11" : "Toàn màn hình  ·  F11";
        Game.EnteredEditor += EditorChanged;
        Game.LeftEditor += EditorChanged;
        Game.ControlsUpdated += SyncRail;
        Tray.IsChecked = prefs.MinimizeToTray;
        Audio.IsChecked = prefs.Audio;
        DarkScreen.IsChecked = prefs.DarkScreen;
        Awake.IsChecked = prefs.Awake;
        NotifyMapping.IsChecked = prefs.MappingNotice;
        Motion.OnShow(AppStatus, y: -4, ms: 145);
        OnTop.IsChecked = prefs.Top;
        (prefs.Quality == 0 ? Light : prefs.Quality == 2 ? Sharp : Balanced).IsChecked = true;
        SetQuality();
        Render();
        if (test) return;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Startup.IsChecked = Registry.GetValue(@"HKEY_CURRENT_USER\" + RunKey, "Mirra", null) is string cmd && cmd.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase);
        trayIcon = new Forms.NotifyIcon {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "Mirra · Điều khiển Android", Visible = true, ContextMenuStrip = new()
        };
        trayIcon.MouseClick += (_,e) => {
            if (e.Button == Forms.MouseButtons.Left) Restore();
        };
        trayIcon.ContextMenuStrip.Items.Add("Mở Mirra", null, (_,_) => Restore());
        trayIcon.ContextMenuStrip.Items.Add("Thoát", null, (_,_) => Dispatcher.InvokeAsync(() => Quit(this, new())));
        poll.Tick += async (_,_) => await Refresh();
        Closing += OnExitRequested;
        Closed += (_,_) => trayIcon.Dispose();
        StateChanged += OnPlayerWindowState;
    }
    void OnPlayerWindowState(object? sender, EventArgs args)
    {
        if (quitting) return;
        if (WindowState == WindowState.Minimized && prefs.MinimizeToTray) {
            Dispatcher.InvokeAsync(() => {
                if (!quitting && WindowState == WindowState.Minimized) Hide();
            });
        }
        if (WindowState != WindowState.Minimized) restoreState = WindowState;
        if (videoReady && WindowState != WindowState.Minimized)
            Dispatcher.InvokeAsync(Video.FitVideo, DispatcherPriority.Loaded);
        bool max = WindowState == WindowState.Maximized;
        Root.Margin = new Thickness(max && !fullscreen ? 8 : 0);
        MaxButton.Content = max ? "\uE923" : "\uE922";
    }

    void ArmExitGuard()
    {
        if (Interlocked.Exchange(ref exitGuard,1) != 0) return;
        _ = Task.Run(async () => {
            await Task.Delay(6000).ConfigureAwait(false);
            // Last resort for a blocked native child or UI dispatcher. Never touch another session.
            try { session?.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            Environment.Exit(0);
        });
    }
    void OnExitRequested(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!quitting) {
            quitting = true;
            closingSignal?.Set();
            poll.Stop();
            ArmExitGuard();
            CancelRescue();
            CancelCast();
            StopWireless();
        }
        if (session == null) return;
        // Let SDL destroy its child HWND before WPF destroys the parent.
        e.Cancel = true;
        StopPlayer(this,new());
    }
    void Restore()
    {
        if (quitting || Dispatcher.HasShutdownStarted) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = restoreState;
        Activate();
        if (videoReady && !stopping) Dispatcher.InvokeAsync(Video.FitVideo, DispatcherPriority.Loaded);
    }
    void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Quit(object sender, RoutedEventArgs e) { if (!quitting) Close(); }
    bool CanFocusGame => videoReady && sessionSerial != null && !stopping && IsActive &&
        Video.IsVisible && !Overlay.IsVisible && (fullscreen || compactPlayer || Game.IsVisible) &&
        !Game.Profile.IsDropDownOpen && !Game.CopySource.IsDropDownOpen &&
        !Game.NameInput.IsKeyboardFocusWithin;
    void FocusGame()
    {
        if (CanFocusGame) Video.FocusVideo();
    }
    void ForwardGameKey(KeyEventArgs e, bool down)
    {
        // Only keys routed to the WPF sidebar come here. Native SDL key
        // messages already go directly to the video child.
        if (e.Handled || !CanFocusGame) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab && (Keyboard.Modifiers & ModifierKeys.Alt) != 0) return;
        if (key is not (Key.LWin or Key.RWin) && (Keyboard.Modifiers & ModifierKeys.Windows) != 0) return;
        if (!(Game.WaitingForKey || Game.Editing || Game.Mapping ||
              key is Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11)) return;
        if (down) Video.FocusVideo();
        e.Handled = Video.ForwardKey(key,down,e.IsRepeat);
    }
    void Keys(object sender, KeyEventArgs e)
    {
        if (e.SystemKey == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0) {
            e.Handled = true;
            Quit(sender,e);
            return;
        }
        ForwardGameKey(e,true);
        if (e.Handled) return;
        if (e.Key == Key.Escape && Overlay.IsVisible) ClosePage(sender,e);
        else if (e.Key == Key.Escape && CastStage.IsVisible) CancelCast();
        else if (e.Key == Key.Escape && RescueStage.IsVisible) CancelRescue();
        if (e.Key == Key.F1 && !fullscreen) GuidePage(sender,e);
        if (e.Key == Key.F11 && !Overlay.IsVisible) { ToggleFullscreen(); e.Handled = true; }
    }
    void Page(StackPanel page, string name)
    {
        bool switching = Overlay.Visibility == Visibility.Visible;
        if (switching && RescuePage.Visibility == Visibility.Visible && page != RescuePage) CancelRescue();
        if (switching && CastPage.Visibility == Visibility.Visible && page != CastPage) CancelCast();
        if (page != WirelessPage) StopWireless();
        bool fromRecovery = switching && (Recovery.Visibility == Visibility.Visible || RecoveryBack.Visibility == Visibility.Visible);
        RecoveryBack.Visibility = fromRecovery && (page == Backup || page == CastPage || page == RescuePage)
            ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.ScrollToTop();
        PageTitle.Text = name;
        // Native video would otherwise cover the WPF dialog.
        Video.Visibility = Visibility.Hidden;
        Overlay.Visibility = Visibility.Visible;
        foreach (var p in new[] { Guide, Backup, Settings, CastPage, RescuePage, WirelessPage, Recovery }) p.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
        KeyboardNavigation.SetTabNavigation(Overlay, KeyboardNavigationMode.Cycle);
        Overlay.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
    void GuidePage(object sender, RoutedEventArgs e) => ShowGuide(false);
    void OpenUsb(object sender, RoutedEventArgs e) => ShowGuide(true);
    void ShowGuide(bool usb)
    {
        GuideWifi.Visibility = GuideTips.Visibility = usb ? Visibility.Collapsed : Visibility.Visible;
        UsbPanel.Visibility = usb ? Visibility.Visible : Visibility.Collapsed;
        Page(Guide,usb ? "Kết nối USB" : "Hướng dẫn kết nối");
        if (usb) UpdateUsbOptions();
    }
    void UpdateUsbOptions()
    {
        var choices = devices.Where(d => d is { Usb:true, Ready:true } && scanError == null).ToArray();
        if (UsbDevices.ItemsSource is not Device[] previous || !choices.SequenceEqual(previous))
        {
            var current = UsbDevices.SelectedItem as Device;
            UsbDevices.ItemsSource = choices;
            UsbDevices.SelectedItem = choices.FirstOrDefault(d => d == current)
                ?? choices.FirstOrDefault(d => d == phone) ?? choices.FirstOrDefault();
        }
        UsbDevices.Visibility = choices.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UsbStatus.Text = scanError != null ? "Không thể kiểm tra ADB. Xem chi tiết trong Cài đặt."
            : choices.Length > 0 ? "Điện thoại đã kết nối qua USB"
            : devices.Any(d => !d.Wireless && d.State is "unauthorized" or "authorizing")
                ? "Hãy xác nhận cho phép gỡ lỗi trên điện thoại." : "Đang chờ cáp USB. Mirra sẽ tự nhận điện thoại khi kết nối.";
        UsbConnect.Content = choices.Length > 0 ? "Bắt đầu chiếu qua USB" : "Quét lại";
        UsbConnect.IsEnabled = !installing;
    }
    async void ConnectUsb(object sender, RoutedEventArgs e)
    {
        if (installing || session != null || quitting) return;
        if (scanError == null && UsbDevices.SelectedItem is Device { Ready:true, Usb:true } target && devices.Contains(target))
        {
            Picker.SelectedItem = target;
            ClosePage(this,new());
            await Mirror(target);
        }
        else if (!scanning && !preview)
        {
            UsbConnect.IsEnabled = false;
            UsbConnect.Content = "Đang quét…";
            await Refresh(true);
        }
    }
    void OpenRecovery(object sender, RoutedEventArgs e) => Page(Recovery,"Cứu hộ & dự phòng");
    void BackupPage(object sender, RoutedEventArgs e)
    {
        Page(Backup,"Dự phòng trên Android");
        ReadPermissions();
    }
    int permissionCheck;
    async void ReadPermissions()
    {
        int version = ++permissionCheck;
        BackupStatus.Text = TargetStatus();
        if (preview || installing || !Overlay.IsVisible || !Backup.IsVisible || phone is not { Ready:true, Usb:true } target) return;
        try
        {
            var result = await Engine.Adb(6,"-s",target.Serial,"shell","dumpsys","package",Package);
            if (version != permissionCheck || installing || phone != target) return;
            bool installed = result.Contains("versionName=");
            bool granted = result.Contains(Permission+": granted=true");
            bool needNotifications = result.Contains("android.permission.POST_NOTIFICATIONS: granted=false");
            BackupStatus.Text = target.Model + "  ·  " + target.Serial + "\n" +
                (!installed ? "Chưa có Mirra USB. Chọn 1. Cài APK." :
                 result.Split('\n').Any(line => line.Trim() is "versionName=1.0" or "versionName=1.1" or "versionName=1.2" or "versionName=1.3" or "versionName=1.4" or "versionName=1.5") ?
                    "Chọn 1. Cài APK để cập nhật lên 1.5.1 và sửa lỗi kết nối khi xem không cần ADB. Mã máy sẽ đổi." :
                 !granted ? "Đã cài APK. Chọn 2. Cấp quyền trên máy tính này." :
                 needNotifications ? "Đã có quyền hệ thống. Cho phép thông báo trên điện thoại." :
                 "Đã có quyền hệ thống. Mở Mirra USB để bật theo dõi.");
        }
        catch (Exception) { if (version == permissionCheck && !installing) BackupStatus.Text = TargetStatus()+" · Chưa đọc được quyền."; }
    }
    void ChooseTheme(object sender, RoutedEventArgs e)
    {
        bool dark = DarkTheme.IsChecked == true;
        if (prefs.DarkTheme == dark) return;
        prefs.DarkTheme = dark;
        Palette.Apply(dark, animate: Motion.Enabled(Settings));
        try { if (!preview) prefs.Save(); }
        catch (Exception error) { Alert("Không lưu được giao diện. " + error.Message); }
    }
    void SettingsPage(object sender, RoutedEventArgs e)
    {
        Details.Text = (scanError ?? "ADB sẵn sàng") + "\n" + (devices.Count == 0 ? "Chưa tìm thấy thiết bị." :
            string.Join("\n", devices.Select(d => $"{d} · {d.State} · {(d.Usb ? "USB" : d.Wireless ? "ADB" : "chưa xác minh USB")}"))) + "\n" + sessionError;
        Page(Settings,"Cài đặt nâng cao");
    }
    void ClosePage(object sender, RoutedEventArgs e)
    {
        StopWireless();
        if (RescuePage.IsVisible) CancelRescue();
        if (CastPage.IsVisible) CancelCast();
        Overlay.Visibility = Visibility.Collapsed;
        if (videoReady) ShowVideo();
        else if (session == null) Action.Focus();
    }
    void Alert(string message) => MirraDialog.Notice(message).ShowFor(this);
    void SetQuality() => QualityInfo.Text = prefs.Quality switch {
        0 => "Tối đa 1024 px  ·  30 fps  ·  4 Mbps",
        2 => "Kích thước gốc  ·  120 fps  ·  24 Mbps",
        _ => "Tối đa 1920 px  ·  60 fps  ·  10 Mbps"
    };
    void Changed(object sender, RoutedEventArgs e)
    {
        prefs.MinimizeToTray = Tray.IsChecked == true;
        prefs.Audio = Audio.IsChecked == true;
        prefs.DarkScreen = DarkScreen.IsChecked == true;
        prefs.Awake = Awake.IsChecked == true;
        prefs.Top = OnTop.IsChecked == true;
        prefs.MappingNotice = NotifyMapping.IsChecked == true;
        prefs.Quality = Light.IsChecked == true ? 0 : Sharp.IsChecked == true ? 2 : 1;
        SetQuality();
        try { if (!preview) prefs.Save(); } catch (Exception error) { Alert("Không lưu được cài đặt. " + error.Message); }
    }
    void ChangeAuto(object sender, RoutedEventArgs e)
    {
        if (Auto.IsChecked == true && phone is not { Ready:true, Usb:true })
        {
            Auto.IsChecked = false;
            Alert("Cắm một điện thoại qua USB và cho phép gỡ lỗi trên máy đó trước khi bật tự chiếu.");
            return;
        }
        prefs.AutoSerial = Auto.IsChecked == true ? phone!.Serial : null;
        prefs.AutoModel = Auto.IsChecked == true ? phone!.Model : null;
        autoOpen.Mark(sessionSerial);
        Changed(sender,e);
        Render();
        TryAuto();
    }
    void ChangeStartup(object sender, RoutedEventArgs e)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (Startup.IsChecked == true) key.SetValue("Mirra", $"\"{Environment.ProcessPath}\" --tray");
            else key.DeleteValue("Mirra", false);
        }
        catch (Exception error) { Startup.IsChecked = Startup.IsChecked != true; Alert(error.Message); }
    }

    async Task Refresh(bool manual = false)
    {
        // Do not restart the ADB server while OTG owns the USB interface.
        if (scanning || quitting || (session != null && sessionSerial == null)
                || castSession != null || CastPage.IsVisible || WirelessPage.IsVisible || rescueSession != null
                || (RescuePage.Visibility==Visibility.Visible && Overlay.Visibility==Visibility.Visible)) return;
        scanning = true;
        if (manual) { Action.IsEnabled = false; ActionName.Text = "Đang quét…"; }
        try
        {
            var next = await Engine.Scan();
            if (manual) await Task.Delay(480);
            scanError = null;
            if (!devices.SequenceEqual(next)) SetDevices(next);
            TryAuto();
        }
        catch (Exception e) { scanError = e.Message; }
        finally { scanning = false; Render(); }
    }
    void SetDevices(List<Device> next)
    {
        devices = next;
        phone = next.FirstOrDefault(x => x.Serial == phone?.Serial)
            ?? next.FirstOrDefault(x => x.Serial == prefs.AutoSerial) ?? next.FirstOrDefault(x => x.Ready) ?? next.FirstOrDefault();
        updating = true;
        Picker.ItemsSource = devices;
        Picker.SelectedItem = phone;
        Picker.Visibility = devices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        updating = false;
        if (!installing) ReadPermissions();
    }
    void SelectDevice(object sender, SelectionChangedEventArgs e)
    {
        if (updating) return;
        phone = Picker.SelectedItem as Device;
        ReadPermissions();
        Render();
    }
    void TryAuto()
    {
        if (quitting || scanError != null || Overlay.IsVisible || castSession != null || rescueSession != null) return;
        if (autoOpen.Next(devices,prefs.AutoSerial,session != null || installing) is Device d)
            _ = Mirror(d);
    }
    void Render()
    {
        Auto.IsChecked = prefs.AutoSerial != null;
        AutoHint.Text = prefs.AutoSerial == null ? "Chọn thiết bị sau khi kết nối" : "Đã lưu · " + prefs.AutoModel;
        Auto.ToolTip = prefs.AutoSerial;
        string title = "Kết nối điện thoại", label = "Đang chờ thiết bị", button = "Quét lại", glyph = "\uE72C";
        string hint = "Chiếu và điều khiển qua USB hoặc Wi-Fi.\nNếu đã tắt gỡ lỗi, chọn Cứu hộ & dự phòng.";
        Brush color = Brushes.DarkOrange;
        if (scanError != null)
        {
            title = "Không thể kết nối"; label = "Lỗi ADB"; hint = "Kiểm tra adb.exe trong thư mục Mirra. Mở Cài đặt để xem chi tiết lỗi."; color = Brushes.Crimson;
        }
        else if (phone is { Ready:true })
        {
            title = phone.Model; label = phone.Usb ? "Đã kết nối USB" : phone.Wireless ? "Đã kết nối Wi-Fi" : "Đã kết nối ADB";
            hint = "Điện thoại đã sẵn sàng để chiếu và điều khiển.";
            button = "Bắt đầu chiếu"; glyph = "\uE768"; color = Brushes.SeaGreen;
        }
        else if (phone != null)
        {
            bool auth = phone.State is "unauthorized" or "authorizing";
            title = auth ? "Cho phép gỡ lỗi" : "Kiểm tra kết nối";
            label = auth ? "Chờ xác nhận" : "Thiết bị chưa sẵn sàng";
            hint = auth ? "Mở khóa điện thoại, chọn “Luôn cho phép từ máy tính này” rồi nhấn Cho phép." : "Mở khóa điện thoại, kiểm tra gỡ lỗi USB và thử rút cáp rồi cắm lại.";
        }
        if (Badge.Text != label) Motion.Enter(ConnectionBadge, y: -4);
        if (Headline.Text != title) Motion.Enter(Headline, y: 5);
        Badge.Text = label; Dot.Fill = color; Headline.Text = title; Hint.Text = hint;
        ActionName.Text = button; ActionIcon.Text = glyph; Action.IsEnabled = !installing;
        ConnectionOptions.IsEnabled = !installing;
        if (Overlay.Visibility == Visibility.Visible && Guide.Visibility == Visibility.Visible && UsbPanel.Visibility == Visibility.Visible) UpdateUsbOptions();
        OtgButton.IsEnabled = session == null && !installing;
        RescueButton.IsEnabled = session == null && !installing && rescueSession == null;
        bool ready = scanError == null && sessionError == null && phone is {Ready:true};
        StatusIcon.SetResourceReference(TextBlock.ForegroundProperty, ready ? "StatusText" : "Muted");
        StatusIcon.Text = ready ? "\uE73E" : "\uE946";
        Status.Text = scanError != null ? "ADB gặp lỗi · Xem Cài đặt" : sessionError != null ? "Phiên bị gián đoạn · Xem Cài đặt"
            : phone is {Ready:true} ? "ADB sẵn sàng   ·   scrcpy 5.1" : "Chưa có kết nối ADB";
        BackupButtons.IsEnabled = !installing && scanError == null && phone is {Ready:true, Usb:true};
    }
    async void MainAction(object sender, RoutedEventArgs e)
    {
        if (session != null) return;
        if (scanError == null && phone is {Ready:true}) await Mirror(phone);
        else await Refresh(true);
    }
    async void Otg(object sender, RoutedEventArgs e)
    {
        var dialog = new MirraDialog("Mở chế độ OTG?",
            "OTG chỉ gửi thao tác chuột và bàn phím. Bạn sẽ xem màn hình trên điện thoại. Chỉ kết nối một điện thoại qua USB.",
            "Mở OTG", "\uE88E");
        if (dialog.ShowFor(this))
        {
            ClosePage(this,new());
            await Mirror(null);
        }
    }
    void SendGame(GameCommand cmd, int value)
    {
        if (!videoReady || sessionSerial == null || stopping) return;
        if (cmd is not (GameCommand.StartName or GameCommand.NameByte or GameCommand.AppStart or GameCommand.AppByte)) Video.FocusVideo();
        Video.SendGameCommand(cmd,value);
    }
    void BeginPlayer(Device? d)
    {
        Restore();
        Home.Visibility = Visibility.Collapsed;
        Player.Visibility = Visibility.Visible;
        Game.ClearState();
        StartPlayerLayout(d != null);
        OtgHelp.Visibility = d == null ? Visibility.Visible : Visibility.Collapsed;
        DeviceName.Text = d?.Model ?? "Điều khiển OTG";
        LiveQuality.Text = d == null ? "Chuột và bàn phím" : (d.Wireless ? "Wi-Fi  ·  " : "") + QualityInfo.Text;
        LiveLabel.Text = "Đang kết nối";
        LiveDot.Fill = Brushes.DarkOrange;
        LoadingText.Text = "Đang kết nối…";
        RailTools.IsEnabled = false;
        StopButton.IsEnabled = true;
        Topmost = prefs.Top;
        Title = "Mirra  ·  " + DeviceName.Text;
        UpdateLayout();
        if (Video.Handle == 0) throw new IOException("Không tạo được vùng chiếu trong Mirra.");
    }
    void VideoReady()
    {
        if (session == null || stopping || quitting) return;
        videoReady = true;
        studio?.Attach(sessionSerial);
        LiveLabel.Text = sessionSerial == null ? "Đang điều khiển" : "Đang chiếu";
        Motion.Enter(LiveLabel, y: -3);
        LiveDot.Fill = Brushes.SeaGreen;
        RailTools.IsEnabled = true;
        if (!preview && sessionSerial is string serial && appWatch == null) {
            appWatch = new();
            _ = WatchApplication(serial, appWatch.Token);
        }
        LoadingText.Text = "";
        if (!Overlay.IsVisible) ShowVideo();
    }
    void ShowVideo()
    {
        Video.Visibility = Visibility.Visible;
        Dispatcher.InvokeAsync(Video.FitVideo, DispatcherPriority.Loaded);
        Dispatcher.InvokeAsync(Video.FocusVideo, DispatcherPriority.Input);
    }
    void Expand(object sender, RoutedEventArgs e) => ToggleFullscreen();
    void ToggleFullscreen()
    {
        if (!fullscreen && (!videoReady || sessionSerial == null || Overlay.IsVisible)) return;
        fullscreen = !fullscreen;
        LayoutPlayer();
        if (fullscreen)
        {
            previousState = WindowState;
            previousChrome = WindowChrome.GetWindowChrome(this);
            WindowState = WindowState.Normal;
            WindowChrome.SetWindowChrome(this, null);
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.CanResize;
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowChrome.SetWindowChrome(this, previousChrome);
            WindowState = previousState;
        }
        Dispatcher.InvokeAsync(Video.FitVideo, DispatcherPriority.Loaded);
        Dispatcher.InvokeAsync(Video.FocusVideo, DispatcherPriority.Input);
    }
    async void PhoneKey(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag:string key } || sessionSerial is not string id || !videoReady) return;
        Video.FocusVideo();
        try { await Engine.Adb(5, "-s", id, "shell", "input", "keyevent", "KEYCODE_" + key); }
        catch (Exception error) { if (sessionSerial == id) Alert(error.Message); }
    }
    async void StopPlayer(object sender, RoutedEventArgs e)
    {
        if (session is not Process active || stopping) return;
        stopping = true;
        studio?.Attach(null);
        StopButton.IsEnabled = false;
        LiveLabel.Text = "Đang dừng…";
        _ = EnsurePlayerExit(active);
        try
        {
            if (!Video.RequestStop()) {
                await Task.Delay(300);
                if (session == active) Video.RequestStop();
            }
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception error)
        {
            if (session == active) { stopping = false; StopButton.IsEnabled = true; Alert(error.Message); }
        }
    }
    static async Task EnsurePlayerExit(Process active)
    {
        await Task.Delay(3500).ConfigureAwait(false);
        try { if (!active.HasExited) active.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
    async Task Mirror(Device? d)
    {
        if (session != null || quitting || castSession != null || rescueSession != null) return;
        sessionSerial = d?.Serial;
        if (d != null && d.Serial == prefs.AutoSerial) autoOpen.Mark(d.Serial);
        sessionError = null;
        try
        {
            if (d != null && !File.Exists(Engine.Binary("scrcpy-server"))) throw new IOException("Thiếu scrcpy-server.");
            BeginPlayer(d);
            if (!preview && d != null) AppLayouts.Prepare(Engine.Root);
            session = Engine.Launch("scrcpy.exe", d == null ? new[] {"--otg"} : prefs.Arguments(d), Video.Handle, !preview && d != null);
            Video.ProcessId = session.Id;
            Render();
            var errors = new StringBuilder();
            session.ErrorDataReceived += (_,line) => {
                if (line.Data != null) lock (errors) {
                    if (errors.Length > 4000) errors.Clear();
                    errors.AppendLine(line.Data);
                }
            };
            session.OutputDataReceived += (process,line) => {
                if (line.Data is string state && state.Length <= 4096 && state.StartsWith("MIRRA_GAME ",StringComparison.Ordinal))
                    Dispatcher.InvokeAsync(() => { if (session == process && !quitting && !stopping) Game.ApplyState(state); });
            };
            session.BeginErrorReadLine();
            session.BeginOutputReadLine();
            // ADB may inherit a redirected pipe. Wait for the renderer itself,
            // without depending on an unrelated process closing its handle.
            var active = session;
            var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            active.Exited += (_,_) => exited.TrySetResult();
            active.EnableRaisingEvents = true;
            if (!active.HasExited) await exited.Task;
            if (!stopping && session.ExitCode == 2 && d != null) autoOpen.Mark(null);
            if (!stopping && session.ExitCode != 0 && session.ExitCode != 2)
                lock (errors) sessionError = $"scrcpy ({session.ExitCode})\n{errors}";
        }
        catch (Exception e) { sessionError = e.Message; }
        finally
        {
            StopAppWatch();
            studio?.Attach(null);
            sequenceDialog?.Close();
            Video.ProcessId = 0;
            videoReady = stopping = false;
            session?.Dispose(); session = null; sessionSerial = null;
            if (quitting) _ = Dispatcher.InvokeAsync(Close);
            else {
                Video.Visibility = Visibility.Hidden;
                if (fullscreen) ToggleFullscreen();
                Player.Visibility = Visibility.Collapsed;
                StartPlayerLayout(false);
                Home.Visibility = Visibility.Visible;
                Topmost = false;
                Title = "Mirra";
                Render();
                if (sessionError != null) {
                    Restore();
                    SettingsPage(this,new());
                }
            }
        }
    }
    string TargetStatus() => phone is { Ready:true, Usb:true } ? phone.ToString() : "Cần một điện thoại đã cấp quyền qua USB.";
    async void Install(object sender, RoutedEventArgs e) => await Manage("install");
    async void Grant(object sender, RoutedEventArgs e) => await Manage("grant");
    async void Revoke(object sender, RoutedEventArgs e) => await Manage("revoke");

    async Task Manage(string op)
    {
        if (installing || phone is not { Ready:true, Usb:true } target || scanError != null) return;
        var dialog = op switch {
            "install" => new MirraDialog("Cài hoặc cập nhật Mirra USB?",
                $"Mirra sẽ cài ứng dụng trên {target}.\n\nNếu nâng cấp từ bản 1.5 trở xuống, hãy ghép lại Xem không cần ADB bằng mã máy mới. Để dùng Cứu hộ USB, bạn cần bật Trợ năng trên điện thoại để chụp màn hình, chạm và vuốt.",
                "Cài đặt", "\uE896"),
            "grant" => new MirraDialog("Cấp quyền cho Mirra USB?",
                $"Cho phép Mirra USB sửa cài đặt hệ thống trên {target} bằng quyền WRITE_SECURE_SETTINGS?",
                "Cấp quyền", "\uE72E"),
            _ => new MirraDialog("Thu hồi quyền của Mirra USB?",
                $"Mirra USB sẽ mất quyền sửa cài đặt hệ thống trên {target}.",
                "Thu hồi quyền", "\uE72E", destructive: true)
        };
        if (!dialog.ShowFor(this)) return;
        installing = true;
        ++permissionCheck;
        Render();
        BackupStatus.Text = "Đang xử lý trên " + target.Model + "…";
        string id = target.Serial;
        try
        {
            var apk = Engine.Binary("Mirra-USB.apk");
            if (op == "install")
            {
                var result = await Engine.Adb(100, "-s",id,"install","-r",apk);
                if (!result.Contains("Success")) throw new IOException(result);
                BackupStatus.Text = "Đã cài Mirra USB. Mở ứng dụng trên Pixel để chia sẻ màn hình. Chỉ cần cấp quyền hệ thống nếu muốn theo dõi USB.";
            }
            else
            {
                if (op == "grant")
                {
                    var path = await Engine.Adb(10,"-s",id,"shell","pm","path",Package);
                    if (!System.Text.RegularExpressions.Regex.IsMatch(path,@"^package:/data/app/[a-zA-Z0-9_~./+=-]+/base\.apk$"))
                        throw new IOException("Cài APK đi kèm Mirra trước khi cấp quyền.");
                    var hash = await Engine.Adb(10,"-s",id,"shell","sha256sum",path[8..]);
                    var expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(apk)));
                    if (!hash.StartsWith(expected+" ",StringComparison.OrdinalIgnoreCase))
                        throw new IOException("APK trên máy khác bản đi kèm. Hãy cài lại trước khi cấp quyền.");
                }
                await Engine.Adb(15,"-s",id,"shell","pm",op,Package,Permission);
                BackupStatus.Text = op == "grant" ? "Đã cấp quyền. Mở Mirra USB trên điện thoại để bật theo dõi." : "Đã thu hồi quyền. Kiểm tra lại cài đặt gỡ lỗi USB trên điện thoại.";
            }
        }
        catch (Exception e) { BackupStatus.Text = "Không hoàn tất. " + e.Message; }
        finally { installing = false; Render(); }
    }
}
