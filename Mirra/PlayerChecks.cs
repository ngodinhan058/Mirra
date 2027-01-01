#if DEBUG
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Mirra;

public partial class MainWindow
{
    // Integration test for a dedicated Android emulator. Never select a physical phone.
    const string EmulatorId = "emulator-5584";
    [DllImport("user32")] static extern nint GetAncestor(nint window, int kind);
    [DllImport("user32")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32")] static extern bool GetClientRect(nint window, out NativeRect rect);
    [DllImport("user32")] static extern bool PostMessageW(nint window, int msg, nint w, nint l);
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int X, Y, Width, Height; }
    static void RunAppChecks()
    {
        if (!File.Exists(Engine.Binary("window-fixture.test"))) throw new Exception("Use an isolated test directory");
        var app = new Application();
        var window = new MainWindow(true) { ShowActivated = false, ShowInTaskbar = false, Left = -8000 };
        window.ContentRendered += window.CheckApps;
        app.Run(window);
    }

    async void CheckApps(object? sender, EventArgs e)
    {
        ContentRendered -= CheckApps;
        string log = Engine.Binary("app-checks.txt");
        File.WriteAllText(log,"");
        async Task Check(Func<bool> expect, string action) {
            for (int i=0; i<80 && !expect(); ++i) await Task.Delay(45);
            if (!expect()) throw new Exception(action + " failed " + RailEdit.ToolTip);
            File.AppendAllText(log,action + " PASS\n");
        }
        try {
            AppLayouts.Prepare(Engine.Root);
            sessionSerial = "fixture";
            BeginPlayer(new Device("fixture","device","USB test",false));
            session = Engine.Launch("InputChecks.exe",[],Video.Handle,true);
            Video.ProcessId = session.Id;
            session.OutputDataReceived += (_,line) => {
                if (line.Data is string state && state.StartsWith("MIRRA_GAME "))
                    Dispatcher.InvokeAsync(() => Game.ApplyState(state));
            };
            session.BeginOutputReadLine();
            await Check(() => videoReady && Game.Suspended,"Launch suspended");
            AlignApplication(AppLayouts.Hsr);
            await Check(() => Game.Mapping && Game.LayoutName=="hsr" && Game.Profile.Items.Count==1,"HSR");
            SendGame(GameCommand.Mapping,0);
            await Check(() => !Game.Mapping && RailEdit.Tag as string == "Paused","F9");
            AlignApplication(null);
            await Check(() => Game.Suspended,"Overlay");
            AlignApplication(AppLayouts.Hsr);
            await Check(() => !Game.Suspended && !Game.Mapping,"F9 survives overlay");
            AlignApplication(AppLayouts.Zzz);
            await Check(() => Game.Mapping && Game.LayoutName=="ZZZ" && Game.Profile.Items.Count==1,"ZZZ");
            SendGame(GameCommand.Edit,0);
            await Check(() => Game.Editing,"F10");
            if (File.Exists(Engine.Binary("sequence-fixture.test"))) {
                foreach (var tool in new[]{GameCommand.Macro, GameCommand.Script}) {
                    bool macro = tool == GameCommand.Macro;
                    SendGame(GameCommand.Place + (int)tool,(180<<16) | (macro ? 120 : 340));
                    await Check(() => Game.WaitingForKey,"Place " + tool);
                    var trigger = macro ? System.Windows.Input.Key.G : System.Windows.Input.Key.H;
                    Video.ForwardKey(trigger,true,false);
                    Video.ForwardKey(trigger,false,false);
                    await Check(() => sequenceDialog is { IsLoaded:true } && sequenceDialog.Request.Macro==macro,
                                "Open " + tool);
                    var editor = sequenceDialog!;
                    if (macro) {
                        editor.AppendStroke(new Point(160,120),new Point(160,120),1000,1060);
                        editor.AppendStroke(new Point(280,180),new Point(400,260),1210,1470);
                    } else editor.Code.Text = "tap 25 30\nwait 200\nhold 60 65 500";
                    editor.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Check(() => sequenceDialog == null,"Apply " + tool);
                }
                SendGame(GameCommand.Edit,0);
                await Check(() => !Game.Editing,"Save sequences");
                string saved = File.ReadAllText(Path.Combine(AppLayouts.Folder,"p."+AppLayouts.Zzz+".ini"));
                await Check(() => saved.Contains("gesture=8,") && saved.Contains("gesture=9,") &&
                    saved.Contains("step=0,150,") && saved.Contains("step=2,500,6000,6500"), "Saved macro and script");
                SendGame(GameCommand.Edit,0);
                await Check(() => Game.Editing,"Reopen editor");
            }
            void SetKeyboard(bool on) {
                Game.KeyboardSwitch.IsChecked = on;
                Game.KeyboardSwitch.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            }
            await Check(() => Game.KeyboardSwitch.IsEnabled && Game.KeyboardSwitch.IsChecked == true,"Switch on");
            SetKeyboard(false);
            SendGame(GameCommand.Edit,0);
            await Check(() => !Game.Editing && !Game.Mapping,"Switch off + Save");
            SendGame(GameCommand.Edit,0);
            await Check(() => Game.Editing && Game.KeyboardSwitch.IsChecked == false,"Switch stays off");
            SetKeyboard(true);
            Game.NewProfile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Check(() => Game.LayoutName=="Unname-1","New draft");
            AlignApplication(AppLayouts.Hsr);
            await Check(() => Game.Suspended && Game.Package==AppLayouts.Zzz && Game.Editing,"Editor pinned");
            Game.ConfirmDiscard = () => true;
            SendGame(GameCommand.RequestDiscard,0);
            await Check(() => !Game.Editing && !Game.Mapping && Game.Profile.Items.Count==1,"Discard switch and layout");
            AlignApplication(AppLayouts.Hsr);
            await Check(() => Game.Mapping && Game.LayoutName=="hsr","Switch after discard");
            AlignApplication("");
            await Check(() => Game.Package=="" && !Game.Mapping && !RailEdit.IsEnabled,"Home");
            AlignApplication("sample.test");
            await Check(() => Game.LayoutName=="Unname-1" && RailEdit.IsEnabled && !Game.Mapping,"Unknown app");
            AlignApplication(AppLayouts.Hsr);
            await Check(() => Game.Mapping && Game.LayoutName=="hsr","Auto-enable on return");
            SendGame(GameCommand.Mapping,0);
            await Check(() => !Game.Mapping,"Temporary disable");
            AlignApplication("");
            await Check(() => Game.Package=="" && !Game.Mapping,"Leave for Home");
            AlignApplication(AppLayouts.Hsr);
            await Check(() => Game.Mapping && Game.LayoutName=="hsr","Auto-enable after F9 and Home");
        } catch (Exception error) { File.AppendAllText(log,error.ToString()); Environment.ExitCode=1; }
        finally {
            if (session is { HasExited:false }) session.Kill();
            session?.Dispose();
            session=null;
            Close();
        }
    }

    // Exercise WPF -> embedded SDL -> keymap with a fake touch controller.
    static void RunInputChecks()
    {
        var app=new Application();
        var window=new MainWindow(true);
        window.ContentRendered+=window.CheckInput;
        app.Run(window);
    }
    async void CheckInput(object? sender,EventArgs args)
    {
        ContentRendered-=CheckInput;
        string log=Engine.Binary("input-checks.txt");
        File.WriteAllText(log,"");
        async Task Expect(Func<bool> condition,string step) {
            for(int i=0;i<100 && !condition();++i) await Task.Delay(40);
            if(!condition()) throw new Exception(step+" failed");
            File.AppendAllText(log,step+" PASS\n");
        }
        void KeyStroke(int vk,int scan,bool alt=false) {
            int data=1 | (scan<<16);
            PostMessageW(Video.Child,alt?0x104:0x100,vk,data);
            PostMessageW(Video.Child,alt?0x105:0x101,vk,unchecked((int)0xc0000000)|data);
        }
        try {
            sessionSerial="test";
            BeginPlayer(new Device("test","device","Mirra · Input test",false));
            // View is only allowed in a foreground window. Let the test runner
            // activate this window before launching the child with its timeout.
            for (int i = 0; !IsActive && i < 500; ++i) await Task.Delay(100);
            if (!IsActive) throw new Exception("Input test needs foreground focus");
            session=Engine.Launch("InputChecks.exe",Array.Empty<string>(),Video.Handle);
            Video.ProcessId=session.Id;
            session.OutputDataReceived+=(_,e)=>{
                if(e.Data is not string line) return;
                Dispatcher.InvokeAsync(()=> {
                    if (line.StartsWith("MIRRA_GAME ")) Game.ApplyState(line);
                    else if(line.StartsWith("CHECK ")) File.AppendAllText(log,line+"\n");
                });
            };
            session.BeginOutputReadLine();
            await Expect(()=>videoReady && Game.IsEnabled,"ready");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--wait-focus") >= 0)
                await Task.Delay(10000);
            Video.FocusVideo();
            await Task.Delay(250);
            SendGame(GameCommand.Edit,1);
            await Expect(()=>Game.Editing,"editor");
            Game.Aim.Focus();
            // Test input uses a 640 x 480 viewport with the default aim location.
            PostMessageW(Video.Child,0x200,0,(216 << 16) | 397);
            for (int i=0; i<2; ++i) {
                PostMessageW(Video.Child,0x201,1,(216 << 16) | 397);
                PostMessageW(Video.Child,0x202,0,(216 << 16) | 397);
            }
            await Expect(()=>!Game.Editor.IsEnabled,"aim KEY?");
            KeyStroke(0x12,0x38,true);
            await Expect(()=>Game.Editor.IsEnabled && Game.AimLabel=="Alt trái","left Alt");
            Game.Add.Focus();
            SendGame(GameCommand.Place + (int)GameCommand.Add,-1);
            await Expect(()=>!Game.Editor.IsEnabled,"touch KEY?");
            KeyStroke(0x47,0x22);
            await Expect(()=>Game.Editor.IsEnabled,"bind G");
            KeyStroke(0x79,0x44);
            await Expect(()=>!Game.Editing && Game.Mapping,"save");
            KeyStroke(0x47,0x22);
            await Expect(()=>File.ReadAllText(log).Contains("CHECK tap"),"tap G");
            KeyStroke(0x57,0x11);
            await Expect(()=>File.ReadAllText(log).Contains("CHECK walk"),"WASD");
            KeyStroke(0x12,0x38,true);
            await Expect(()=>Game.Hint.Text.Contains("thả chuột"),"enter View");
            await Expect(()=>File.ReadAllText(log).Contains("CHECK move"),"camera drag");
            KeyStroke(0x12,0x38,true);
            await Expect(()=>!Game.Hint.Text.Contains("thả chuột") && File.ReadAllText(log).Contains("CHECK lift"),"exit View");
            Video.ForwardKey(System.Windows.Input.Key.LeftAlt,true,false);
            Video.ForwardKey(System.Windows.Input.Key.LeftAlt,false,false);
            await Expect(()=>Game.Hint.Text.Contains("thả chuột"),"sidebar Alt");
            Game.Edit.Focus();
            await Expect(()=>!Game.Hint.Text.Contains("thả chuột"),"release on loss of focus");
            Video.FocusVideo();
            KeyStroke(0x12,0x38,true);
            await Expect(()=>Game.Hint.Text.Contains("thả chuột"),"resume View");
            KeyStroke(0x1b,0x01);
            await Expect(()=>!Game.Hint.Text.Contains("thả chuột"),"Esc");
            File.AppendAllText(log,"PASS\n");
        } catch(Exception ex) { File.AppendAllText(log,ex+"\n"); Environment.ExitCode=1; }
        finally {
            if(session!=null) {
                if(!session.HasExited) {
                    Video.RequestStop();
                    if(!session.WaitForExit(1000)) session.Kill();
                }
                File.AppendAllText(log,await session.StandardError.ReadToEndAsync());
            }
            Environment.Exit(Environment.ExitCode);
        }
    }
    // Exercise the real Mirror/Closing paths against a disposable SDL child.
    static void RunExitChecks(string scenario)
    {
        if (!File.Exists(Engine.Binary("window-fixture.test"))) throw new InvalidOperationException();
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var w = new MainWindow(true) { ShowInTaskbar=false, ShowActivated=false, Opacity=0 };
        var log = Engine.Binary("exit-" + scenario + ".txt");
        w.Closing += w.OnExitRequested;
        w.StateChanged += w.OnPlayerWindowState;
        w.prefs.MinimizeToTray = true;
        w.ContentRendered += Start;
        app.Run(w);
        if (!w.quitting || w.session != null) throw new Exception("incomplete exit");
        File.AppendAllText(log,"PASS");
        async void Start(object? sender, EventArgs args)
        {
            w.ContentRendered -= Start;
            File.WriteAllText(log,"");
            try {
                if (scenario != "home") {
                    _ = w.Mirror(new Device(scenario,"device","Test",false));
                    for (int i = 0; i < 150 && !w.videoReady; i++) await Task.Delay(50);
                    if (!w.videoReady || w.session == null) throw new Exception("No test video");
                    File.AppendAllText(log,w.session.Id + " ");
                }
                if (scenario == "normal") {
                    await Task.Delay(200);
                    if (!w.Rail.IsVisible || !w.RailFull.IsEnabled || !GetClientRect(w.Video.Child,out var wide))
                        throw new Exception("Compact player");
                    var railPosition = w.RailFull.PointToScreen(new Point());
                    w.Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
                    await Task.Delay(250);
                    if (!w.RailFull.IsVisible || (w.RailFull.PointToScreen(new Point()) - railPosition).Length >= 1 ||
                        !w.Controls.IsVisible || !GetClientRect(w.Video.Child,out var reduced) || reduced.Width >= wide.Width)
                        throw new Exception("Expand panel");
                    w.Game.ApplyState("MIRRA_GAME 241 0 128 10 5 4C414C 5A5A5A 687372");
                    await Task.Delay(250);
                    if (!w.Rail.IsVisible || !GetClientRect(w.Video.Child,out var restored) || restored.Width != wide.Width)
                        throw new Exception("Restore rail");
                    w.Width = 448;
                    await Task.Delay(150);
                    w.Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
                    await Task.Delay(150);
                    if (w.ActualWidth < 679) throw new Exception("Portrait editor");
                    w.Game.ApplyState("MIRRA_GAME 241 0 128 10 5 4C414C 5A5A5A 687372");
                    await Task.Delay(200);
                    if (Math.Abs(w.ActualWidth - 448) > 2) throw new Exception("Portrait restore");
                }
                if (scenario == "tray") {
                    w.Minimize(w,new());
                    await Task.Delay(200);
                    if (w.IsVisible || w.session == null) throw new Exception("Tray");
                    w.Restore();
                    await Task.Delay(200);
                    if (!w.IsVisible || !w.Video.IsVisible || w.Video.Child == 0) throw new Exception("Restore");
                }
                if (scenario == "fullscreen") {
                    w.ToggleFullscreen();
                    await Task.Delay(200);
                    if (w.Rail.IsVisible || w.Controls.IsVisible) throw new Exception("Fullscreen rail");
                    w.ToggleFullscreen();
                    await Task.Delay(200);
                    if (!w.Rail.IsVisible || w.Controls.IsVisible) throw new Exception("Fullscreen restore");
                    w.Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
                    await Task.Delay(250);
                    w.RailFull.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.Delay(200);
                    if (w.Rail.IsVisible || w.Controls.IsVisible || !w.fullscreen) throw new Exception("Expanded F11");
                    w.ToggleFullscreen();
                    await Task.Delay(200);
                    if (!w.RailFull.IsVisible || !w.Controls.IsVisible) throw new Exception("Expanded F11 restore");
                    w.ToggleFullscreen();
                }
                if (scenario == "alt-f4") PostMessageW(w.Video.Child,0x104,0x73,0x203e0001);
                else if (scenario == "fullscreen") w.Close();
                else w.ExitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            } catch (Exception error) {
                File.AppendAllText(log,error.ToString());
                w.session?.Kill();
                Environment.Exit(1);
            }
        }
    }
    static void RunCloseChecks()
    {
        var app=new Application();
        var window=new MainWindow(true);
        window.ContentRendered+=window.CheckClose;
        app.Run(window);
    }
    async void CheckClose(object? sender,EventArgs args)
    {
        ContentRendered-=CheckClose;
        string path=Engine.Binary("close-tests.txt");
        File.WriteAllText(path,"");
        try {
            foreach (string test in new[]{"normal","stall","alt-f4"}) {
                videoReady=stopping=false;
                sessionSerial="test";
                BeginPlayer(new Device("test","device","USB test",false));
                session=Engine.Launch("WindowChecks.exe",new[]{test},Video.Handle);
                Video.ProcessId=session.Id;
                for (int i=0;!videoReady && i<300 && !session.HasExited;i++) await Task.Delay(60);
                if (!videoReady) throw new Exception(session.HasExited ? $"exit {session.ExitCode} {await session.StandardError.ReadToEndAsync()}" : $"not ready {Video.Child}");
                Width=Width==925 ? 960 : 925;
                await Task.Delay(350);
                for(int i=0;;i++) {
                    GetClientRect(Video.Handle,out var host);
                    GetClientRect(Video.Child,out var child);
                    if(host.Width>1 && host.Width==child.Width && host.Height==child.Height) break;
                    if(i==25) throw new Exception($"size {host.Width}x{host.Height} vs {child.Width}x{child.Height}");
                    await Task.Delay(80);
                }
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                bool alt=false;
                if (test=="alt-f4") {
                    Video.QuitRequested+=()=>alt=true;
                    Closing+=(_,e)=>{ e.Cancel=true; StopPlayer(this,new()); };
                    PostMessageW(Video.Child,0x104,0x73,0x203e0001);
                } else StopPlayer(this,new());
                await session.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
                if (test=="stall" && elapsed.ElapsedMilliseconds<3200) throw new Exception("did not stall");
                if (test=="alt-f4" && !alt) throw new Exception("Alt+F4 not handled");
                if (test=="normal" && session.ExitCode!=0) throw new Exception("unclean shutdown");
                File.AppendAllText(path,test+" PASS\n");
                Video.ProcessId=0;
                session.Dispose(); session=null;
            }
            File.AppendAllText(path,"PASS\n");
        } catch (Exception error) { File.AppendAllText(path,error.ToString()); Environment.ExitCode=1; }
        finally { Environment.Exit(Environment.ExitCode); }
    }
    // Interactive preview uses the separate test folder and the disposable AVD.
    static void RunPlayerDemo()
    {
        if (!File.Exists(Engine.Binary("disposable-keymap.test"))) return;
        var app = new Application();
        var window = new MainWindow(true);
        window.Closing += (_,e) => {
            if (window.session == null) return;
            e.Cancel = true;
            window.quitting = true;
            window.StopPlayer(window,new());
        };
        window.ContentRendered += window.ShowPlayerDemo;
        app.Run(window);
    }
    async void ShowPlayerDemo(object? sender, EventArgs args)
    {
        ContentRendered -= ShowPlayerDemo;
        try {
            var name = await Engine.Adb(6,"-s",EmulatorId,"emu","avd","name");
            if (!name.StartsWith("MirraTest\n") && !name.StartsWith("MirraTest\r")) return;
            prefs.Audio = false;
            var play = Mirror(new Device(EmulatorId,"device","Giả lập MirraTest",false));
            for (int i=0; i<150 && (!videoReady || !Game.IsEnabled) && !play.IsCompleted; i++)
                await Task.Delay(150);
            if (videoReady) SendGame(GameCommand.Edit,1);
            await play;
        }
        catch (Exception error) { Alert(error.Message); }
        finally { Close(); }
    }

    static void RunPlayerChecks()
    {
        var app = new Application();
        var window = new MainWindow(true);
        window.ContentRendered += window.TestPlayer;
        app.Run(window);
    }
    async void TestPlayer(object? sender, EventArgs args)
    {
        ContentRendered -= TestPlayer;
        string log = Engine.Binary("player-checks.log");
        File.WriteAllText(log,"");
        void Check(bool ok, string label)
        {
            if (!ok) throw new Exception(label + " " + sessionError);
            File.AppendAllText(log, label + " OK\n");
        }
        NativeRect Size()
        {
            GetClientRect(Video.Handle, out var host);
            GetClientRect(Video.Child, out var child);
            Check(host.Width == child.Width && host.Height == child.Height && host.Width > 1,
                $"host {host.Width}x{host.Height}, video {child.Width}x{child.Height}");
            return host;
        }
        void F11()
        {
            PostMessageW(Video.Child,0x100,0x7A,0x00570001);
            PostMessageW(Video.Child,0x101,0x7A,unchecked((int)0xC0570001));
        }
        try {
            var name = await Engine.Adb(6,"-s",EmulatorId,"emu","avd","name");
            Check(name.StartsWith("MirraTest"),"test emulator");
            prefs.Audio = false;
            var play = Mirror(new Device(EmulatorId,"device","Pixel 6 Pro",false));
            for(int i=0; i<200 && !videoReady && !play.IsCompleted; i++) await Task.Delay(150);
            Check(videoReady,"ready");
            await Task.Delay(750);
            Check(Video.Child != 0 && GetAncestor(Video.Child,2) == new WindowInteropHelper(this).Handle
                && IsWindowVisible(Video.Child),"single window");
            Size();
            Width = 910; Height = 622;
            await Task.Delay(400);
            Size();
            SettingsPage(this,new());
            await Task.Delay(300);
            Check(!IsWindowVisible(Video.Child),"modal");
            ClosePage(this,new());
            await Task.Delay(350);
            Check(IsWindowVisible(Video.Child),"return");
            // The MirraTest fixture runs Mirra USB at 576x1248. Click only
            // the initial action, then dismiss its dialog using the side panel.
            var tree = await Engine.Adb(8,"-s",EmulatorId,"shell","uiautomator dump /data/local/tmp/player.xml >/dev/null && cat /data/local/tmp/player.xml");
            if (tree.Contains("io.mirra.usb") && tree.Contains("Bật theo dõi USB") && tree.Contains("[56,399][520,475]"))
            {
                var rect = Size();
                var point = (rect.Height * 437 / 1248 << 16) | (rect.Width / 2);
                PostMessageW(Video.Child,0x200,0,point);
                PostMessageW(Video.Child,0x201,1,point);
                await Task.Delay(110);
                PostMessageW(Video.Child,0x202,0,point);
                await Task.Delay(550);
                tree = await Engine.Adb(8,"-s",EmulatorId,"shell","uiautomator dump /data/local/tmp/player.xml >/dev/null && cat /data/local/tmp/player.xml");
                Check(tree.Contains("Bật theo dõi USB?"), "mouse mapping");
                PhoneKey(new Button { Tag="BACK" },new());
                await Task.Delay(600);
                tree = await Engine.Adb(8,"-s",EmulatorId,"shell","uiautomator dump /data/local/tmp/player.xml >/dev/null && cat /data/local/tmp/player.xml");
                Check(!tree.Contains("Bật theo dõi USB?") && tree.Contains("Bật theo dõi USB"),"Back");
            }
            Check(Game.IsEnabled && !Game.Hints, "sidebar ready without hints");
            async Task GameAction(GameCommand cmd, Func<bool> result, int value=1)
            {
                SendGame(cmd,value);
                for (int i=0; i<30 && !result(); i++) await Task.Delay(100);
                Check(result(),cmd.ToString());
            }
            await GameAction(GameCommand.Mapping, () => Game.Mapping);
            await GameAction(GameCommand.Hints, () => Game.Hints);
            await GameAction(GameCommand.Hints, () => !Game.Hints);
            await GameAction(GameCommand.Stretch, () => Game.Stretch);
            await GameAction(GameCommand.Stretch, () => !Game.Stretch);
            await GameAction(GameCommand.Edit, () => Game.Editing);
            // Only edit the throwaway profiles in the test output directory.
            if (File.Exists(Engine.Binary("disposable-keymap.test"))) {
                await Task.Delay(350);
                Check(GetClientRect(Video.Child, out var size) && size.Width > 0 && size.Height > 0,
                      "editor viewport");
                int Center(int percent) => (size.Height * percent / 100 << 16) | size.Width / 2;
                int? middle = Video.PlacementAt(Video.PointToScreen(new Point(Video.ActualWidth/2,Video.ActualHeight/2)));
                Check(middle.HasValue && Math.Abs((middle.Value & 65535)-size.Width/2)<=1 &&
                    Math.Abs((middle.Value >> 16)-size.Height/2)<=1, "drop coordinate conversion");
                Check(Video.PlacementAt(Game.Add.PointToScreen(new Point())) == null, "reject sidebar drop");
                foreach (var tool in new[]{GameCommand.MouseLeft,GameCommand.MouseRight}) {
                    await GameAction(GameCommand.Place + (int)tool,
                        () => !Game.WaitingForKey && (tool == GameCommand.MouseLeft ? Game.HasLeftMouse : Game.HasRightMouse),
                        Center(tool == GameCommand.MouseLeft ? 62 : 80));
                }
                // Exercise the real SDL event queue, without moving the desktop pointer.
                PostMessageW(Video.Child,0x200,0,Center(14));
                PostMessageW(Video.Child,0x201,1,Center(14));
                // A synthetic WM_MOUSEMOVE is reconciled with the actual Windows
                // button state and would generate a release at the starting point.
                // Test coalesced motion here, sampled curves in KeymapChecks.c.
                await Task.Delay(190);
                PostMessageW(Video.Child,0x202,0,Center(39));
                for (int i=0; i<30 && !Game.WaitingForKey; i++) await Task.Delay(100);
                Check(Game.WaitingForKey,"swipe prompt");
                Check(Video.ForwardKey(System.Windows.Input.Key.G,true,false),"forward G");
                Video.ForwardKey(System.Windows.Input.Key.G,false,false);
                for (int i=0; i<30 && Game.WaitingForKey; i++) await Task.Delay(100);
                Check(!Game.WaitingForKey && Game.Edit.IsEnabled, "swipe key");
            }
            await GameAction(GameCommand.Edit, () => !Game.Editing);
            if (File.Exists(Engine.Binary("disposable-keymap.test"))) {
                string config = File.ReadAllText(Engine.Binary("scrcpy_keymap.ini"));
                Check(config.Contains("lmb=1,") && config.Contains("rmb=1,") &&
                      config.Contains("gesture=5,"),"saved buttons and swipe");
            }
            if (Game.Profile.Text == "ZZZ" && Game.Profile.Items.Count > 1) {
                await GameAction(GameCommand.Edit, () => Game.Editing && Game.Profile.IsVisible);
                await Task.Delay(350);
                foreach (int index in new[]{1,0}) {
                    Game.Profile.IsDropDownOpen = true;
                    await Task.Delay(200);
                    Check(Game.Profile.IsDropDownOpen && Game.Profile.ItemContainerGenerator.ContainerFromIndex(index)
                          is ComboBoxItem { IsVisible:true }, "profile list");
                    Game.Profile.SelectedIndex = index;
                    Game.Profile.IsDropDownOpen = false;
                    string target = index == 1 ? "hsr" : "ZZZ";
                    // The tooltip is refreshed only when the renderer confirms the selection.
                    bool Selected() => Game.Profile.Text == target &&
                        Game.Profile.ToolTip as string == "Cấu hình · " + target;
                    for (int i=0; i<30 && !Selected(); ++i) await Task.Delay(100);
                    Check(Selected(), "selected " + target);
                }
                await GameAction(GameCommand.Edit, () => !Game.Editing);
            }
            F11();
            await Task.Delay(750);
            Check(fullscreen,"F11");
            Size();
            F11();
            await Task.Delay(750);
            Check(!fullscreen,"restore F11");
            Size();
            StopPlayer(this,new());
            await play.WaitAsync(TimeSpan.FromSeconds(6));
            Check(session == null && Home.IsVisible && !Player.IsVisible,"stop");
            File.AppendAllText(log,"PASS\n");
        }
        catch (Exception e) { File.AppendAllText(log,e.ToString()); Environment.ExitCode = 1; }
        finally {
            if (session != null) { StopPlayer(this,new()); await Task.Delay(4000); }
            Close();
        }
    }
}
#endif
