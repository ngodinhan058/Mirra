using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mirra;
public partial class MainWindow
{
    // Render directly from WPF without interacting with the desktop or a user's phone.
    void Test()
    {
        Directory.CreateDirectory("build");
        RenderTargetBitmap Snapshot(string name, FrameworkElement ui, int w, int h)
        {
            ui.Measure(new Size(w,h));
            ui.Arrange(new Rect(0,0,w,h));
            ui.UpdateLayout();
            var bitmap = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            bitmap.Render(ui);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create("build/" + name + ".png");
            encoder.Save(file);
            return bitmap;
        }
        static void Require(bool ok, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        { if (!ok) throw new InvalidOperationException($"Mirra check failed at line {line}"); }
        var test = Device.Parse("List of devices attached\nemulator-5554 device\n192.168.0.1:5555 device\nadb-sample._adb-tls-connect._tcp device\n123 device usb:1 model:Pixel_6_Pro transport_id:5\nother unauthorized\nabc offline");
        Require(test.Count == 5 && test[0].Model == "Pixel 6 Pro" && test[1].State == "unauthorized" && test[2].State == "offline");
        Require(test.Skip(3).All(d => d.Wireless && !d.Usb && d.Ready));
        Require(Device.Parse("127.0.0.1:5555 device\n10.0.0.2:43123 offline\ninvalid:port device").Count == 0);
        Require(!WirelessAdb.Endpoint("192.168.1.2:0",out _) && !WirelessAdb.Endpoint("192.168.1.2:65536",out _));
        var qr = new WirelessAdb.PairQr();
        Require(qr.Payload == $"WIFI:T:ADB;S:{qr.Name};P:{qr.Password};;" && qr.Name != new WirelessAdb.PairQr().Name);
        var services = WirelessAdb.Services($"studio-other _adb-tls-pairing._tcp 192.168.1.3:49110\n{qr.Name} _adb-tls-pairing._tcp. 192.168.1.2:49111\nadb-demo _adb-tls-connect._tcp 192.168.1.2:49112");
        Require(WirelessAdb.QrTarget(services,qr.Name) == "192.168.1.2:49111");
        Require(WirelessAdb.ConnectTarget(services,"192.168.1.2:49111","adb-demo") == "192.168.1.2:49112");
        Require(WirelessAdb.ConnectTarget(services,"192.168.1.2:49111","adb-wrong") == null);
        Require(WirelessAdb.ConnectTarget(services,"192.168.1.2:49112",null) == null);
        var auto = new AutoOpen();
        Require(auto.Next(test,null,false)==null && auto.Next(test,"other",false)==null && auto.Next(test,"123",true)==null);
        Require(auto.Next(test,"123",false)==test[0] && auto.Next(test,"123",false)==null);
        Require(auto.Next([], "123",false)==null && auto.Next([test[0] with {Usb=false}],"123",false)==null);
        Require(auto.Next(test,"123",false)==test[0]);
        Require(prefs.Arguments(test[0]).Contains("--serial=123"));
        var focus = new ForegroundApp { Home = "org.example.home" };
        static string Dump(string p) => "mCurrentFocus=Window{a0 u0 " + p + "/.Main}\nmFocusedApp=ActivityRecord{a3 u0 " + p + "/.Main t3}\nisKeyguardShowing=false";
        Require(focus.Sample(Dump(AppLayouts.Hsr)) == null && focus.Sample(Dump(AppLayouts.Hsr)) == AppLayouts.Hsr);
        Require(focus.Sample(Dump(AppLayouts.Hsr).Replace("=false","=true")) == null);
        Require(focus.Sample(Dump(AppLayouts.Zzz)) == null && focus.Sample(Dump(AppLayouts.Zzz)) == AppLayouts.Zzz);
        Require(focus.Sample(Dump("org.example.home")) == null && focus.Sample(Dump("org.example.home")) == "");
        Require(focus.Sample(Dump("com.android.systemui")) == null && focus.Sample(Dump("com.android.systemui")) == null);
        Require(!AppLayouts.Valid("../test") && !AppLayouts.Valid("test.abc/def"));
        var root = Path.Combine("build","library-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string legacy = Path.Combine(root,"scrcpy_keymap.ini");
        File.WriteAllText(legacy,"[profile:ZZZ]\njoystick=1,0,0,0\n[profile:hsr]\njoystick=1,1,1,1\n");
        AppLayouts.Prepare(root);
        string fileZ = Path.Combine(root,"Keymaps","p." + AppLayouts.Zzz + ".ini");
        string original = File.ReadAllText(fileZ);
        AppLayouts.Prepare(root);
        var apps = AppLayouts.Read(Path.Combine(root,"Keymaps"));
        Require(apps.Count == 2 && apps.Single(a => a.Package == AppLayouts.Zzz).Names.Single() == "ZZZ");
        Require(original == File.ReadAllText(fileZ) && !original.Contains("hsr"));
        Snapshot("Home",Root,1000,742);
        Snapshot("HomeSmall",Root,870,540);
        foreach (var method in new[] {UsbButton, WifiButton, RecoveryButton}) {
            var p = method.TranslatePoint(new Point(),Root);
            Require(method.ActualWidth >= 228 && p.Y + method.ActualHeight <= 540 && p.X + method.ActualWidth <= 870);
        }
        Press(UsbButton);
        Require(UsbPanel.Visibility == Visibility.Visible && UsbDevices.Items.Count == 0);
        Snapshot("Usb",Root,870,540);
        SetDevices(test); Render();
        Require(UsbDevices.Items.Count == 1 && UsbDevices.SelectedItem is Device selectedUsb && selectedUsb == test[0]);
        Snapshot("UsbConnected",Root,1000,742);
        SetDevices([]); Render();
        Require(UsbDevices.Items.Count == 0);
        ClosePage(this,new());
        Press(RecoveryButton);
        Snapshot("Recovery",Root,1000,742);
        Press(BackupButton);
        Require(RecoveryBack.Visibility == Visibility.Visible && Backup.Visibility == Visibility.Visible);
        Press(RecoveryBack);
        Press(RescueButton);
        Require(RecoveryBack.Visibility == Visibility.Visible && RescuePage.Visibility == Visibility.Visible);
        Press(RecoveryBack);
        Press(CastButton);
        Require(RecoveryBack.Visibility == Visibility.Visible && CastPage.Visibility == Visibility.Visible);
        Press(RecoveryBack);
        Require(Recovery.Visibility == Visibility.Visible && RecoveryBack.Visibility == Visibility.Collapsed);
        ClosePage(this,new());
        Press(WifiButton);
        Snapshot("WirelessCode",Root,1000,742);
        Require(WifiPinPanel.IsVisible == WifiForm.IsVisible && WifiQr.Source == null);
        ShowWifiMode(WifiQrTab);
        Snapshot("WirelessQr",Root,1000,742);
        Require(WifiQr.Source != null && WifiForm.Visibility == Visibility.Collapsed);
        ShowWifiMode(WifiKnownTab);
        Snapshot("WirelessConnect",Root,1000,742);
        Require(WifiQr.Source == null && WifiPinPanel.Visibility == Visibility.Collapsed);
        SetDevices([test[0],new Device("192.168.1.20:41001","device","Pixel 6 Pro",false)]);
        ShowWifiMode(WifiKnownTab);
        Require(WifiDevices.SelectedItem is Device { Wireless:true } && WifiFields.Visibility == Visibility.Collapsed);
        Snapshot("WirelessReady",Root,1000,742);
        ClosePage(this,new());
        Snapshot("WirelessHome",Root,1000,742);
        SetDevices([]);
        OpenRescue(this,new());
        Snapshot("Rescue",Root,1000,742);
        ClosePage(this,new());
        OpenCast(this,new());
        Snapshot("Cast",Root,870,650);
#if DEBUG
        using (var identity=System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256)) {
            byte[] challenge=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes("build/usb-proof.bin",challenge.Concat(RescueProof(identity,challenge)).ToArray());
            File.WriteAllText("build/usb-check.txt",Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(identity.ExportSubjectPublicKeyInfo())));
        }
        var local = System.Net.IPAddress.Parse("192.168.5.10");
        var gateway = System.Net.IPAddress.Parse("192.168.5.1");
        var other = System.Net.IPAddress.Parse("192.168.5.11");
        var link = new Link(local,0xffffff00,gateway,true);
        var answer = System.Text.Encoding.ASCII.GetBytes("MIRRA/1 HERE 012345678901234567890123456789AB");
        Require(AcceptReply(link,new(answer,new(gateway,CastPort)),answer));
        Require(!AcceptReply(link,new(answer,new(other,CastPort)),answer));
        Require(!AcceptReply(link,new(answer,new(gateway,CastPort+1)),answer));
        Require(!AcceptReply(link,new(answer,new(gateway,CastPort)),new byte[45]));
        Require(AcceptReply(link with { Usb=false },new(answer,new(other,CastPort)),answer));
        Require(!AcceptReply(link with { Usb=false },new(answer,new(System.Net.IPAddress.Parse("192.168.9.2"),CastPort)),answer));
        var ranked = RankPhones([new(other,false,true),new(gateway,true,false),new(gateway,true,true)]);
        Require(ranked.Length==2 && ranked[0].Usb && ranked[0].Responded);
        ShowFound(ranked);
        Require(CastAddress.Text==gateway.ToString() && Nearby.Children.Count==2);
        CastAddress.Text = "192.168.5.20";
        ShowFound([new(other,false,true)]);
        Require(CastAddress.Text=="192.168.5.20");
        if (Environment.GetCommandLineArgs().Contains("--test-discovery")) {
            StartDiscovery();
            var links = LocalLinks().ToArray();
            var found = System.Threading.Tasks.Task.Run(async () =>
                await System.Threading.Tasks.Task.WhenAll(links.Select(l => FindPhones(l,default)))).GetAwaiter().GetResult();
            var devicesFound = RankPhones(found.SelectMany(x => x).Concat(links.Where(l => l.Usb).Select(l => new Found(l.Target,true,false))));
            ShowFound(devicesFound);
            Snapshot("CastDiscovery",Root,870,650);
            File.WriteAllText("build/discovery.txt",$"USB links {links.Count(l => l.Usb)}, replies {found.Sum(f => f.Count)}, form IP {CastAddress.Text}");
        }
#endif
        ClosePage(this,new());
        var icon = new DrawingVisual();
        using (var dc = icon.RenderOpen())
            dc.DrawRectangle(new VisualBrush(Logo), null, new Rect(0,0,256,256));
        var pixels = new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);
        pixels.Render(icon);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(pixels));
        using var data = new MemoryStream();
        png.Save(data);
        using (var ico = new BinaryWriter(File.Create("build/Mirra.ico")))
        {
            ico.Write(new byte[] { 0,0,1,0,1,0, 0,0,0,0,1,0,32,0 });
            ico.Write((int)data.Length);
            ico.Write(22);
            ico.Write(data.ToArray());
        }
        SetDevices(test); Render();
        Snapshot("Connected",Root,870,720);
        Require(Picker.TranslatePoint(new Point(Picker.ActualWidth,0),Root).X < 500 && Picker.ActualWidth >= 200);
        Picker.SelectedIndex = 1;
        Require(Headline.Text == "Cho phép gỡ lỗi");
        Snapshot("Confirm",Root,1000,742);
        BackupPage(this,new());
        Snapshot("Backup",Root,1000,742);
        GuidePage(this,new());
        Snapshot("Guide",Root,1000,742);
        SettingsPage(this,new());
        Snapshot("Options",Root,1000,742);
        void Theme(bool dark) {
            var option = dark ? DarkTheme : LightTheme;
            option.IsChecked = true;
            Press(option);
            Require(prefs.DarkTheme == dark &&
                System.Text.Json.JsonSerializer.Deserialize<Preferences>(System.Text.Json.JsonSerializer.Serialize(prefs))!.DarkTheme == dark);
        }
        Theme(true);
        Snapshot("OptionsDark",Root,1000,742);
        Require(((SolidColorBrush)DialogCard.Background).Color.R < 60);
        Overlay.Visibility = Visibility.Collapsed;
        Snapshot("HomeDark",Root,1000,742);
        Press(RecoveryButton);
        Snapshot("RecoveryDark",Root,870,540);
        ClosePage(this,new());
        Home.Visibility = Visibility.Collapsed;
        Player.Visibility = Visibility.Visible;
        DeviceName.Text = "Pixel 6 Pro";
        sessionSerial = "123";
        LiveQuality.Text = QualityInfo.Text;
        LiveLabel.Text = "Đang chiếu";
        LiveDot.Fill = Brushes.SeaGreen;
        OtgHelp.Visibility = Visibility.Collapsed;
        StartPlayerLayout(true);
        Snapshot("RailDark",Root,1000,742);
        Require(((SolidColorBrush)Rail.Background).Color.R < 60);
        Theme(false);
        Game.ApplyState("MIRRA_GAME 241 0 128 10 5 4C414C 5A5A5A 687372");
        Snapshot("Rail",Root,1000,742);
        Require(compactPlayer && Controls.Visibility == Visibility.Collapsed &&
                Rail.Visibility == Visibility.Visible && RailEdit.Tag as string == "On" && RailTools.Children.Count == 4 &&
                Rail.ActualWidth <= 53 && RailEdit.ActualHeight >= 30 && RailStop.ActualHeight >= 30);
        double wideStage = Stage.ActualWidth;
        var fullPosition = RailFull.TranslatePoint(new Point(),Root);
        Snapshot("RailNarrow",Root,448,540);
        Require(PlayerTitle.ActualWidth >= 100);
        Require(RailEdit.ActualHeight >= 26 && RailStop.ActualHeight >= 26 && Stage.ActualWidth >= 375);
        GameCommand? sentRail = null;
        Game.Send = (cmd,_) => sentRail = cmd;
        Press(RailEdit); Require(sentRail == GameCommand.Edit);
        Press(RailHints); Require(sentRail == GameCommand.Hints);
        Press(RailStretch); Require(sentRail == GameCommand.Stretch);
        Game.Send = null;
        Require(Game.CancelEdits.Visibility == Visibility.Collapsed && Controls.Visibility == Visibility.Collapsed);
        Require(Game.Mapping && !Game.Stretch);
        Game.ApplyState("MIRRA_GAME 505 0 128 10 5 4C414C 5A5A5A 687372");
        Require(Game.Stretch && Game.Hint.Text.Contains("thả chuột"));
        Require(compactPlayer && RailStretch.Tag as string == "On");
        Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
        Require(Game.Editing && !compactPlayer);
        Game.ApplyState("MIRRA_GAME 241 0 128 10 5 4C414C 5A5A5A 687372");
        Require(compactPlayer);
        Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
        Snapshot("Editor",Root,1000,742);
        Require(!compactPlayer && Math.Abs(wideStage - Stage.ActualWidth - Controls.ActualWidth) < 1);
        Require(Controls.Visibility == Visibility.Visible && Rail.Visibility == Visibility.Visible);
        Require((RailFull.TranslatePoint(new Point(),Root) - fullPosition).Length < 1);
        Require(RailFull.ToolTip.ToString()!.Contains("F11") && OtgFooter.Visibility == Visibility.Collapsed);
        Snapshot("EditorTall",Root,1120,914);
        Require(Game.GestureTools.Children.Count == 14);
        var request = SequenceRequest.Read("21:8:2:0:0:600:400:0")!;
        var macro = new SequenceDialog(request,Video);
        macro.CaptureArea.Width=600;
        macro.CaptureArea.Height=400;
        macro.AppendStroke(new Point(150,100),new Point(150,100),1000,1075);
        macro.AppendStroke(new Point(300,200),new Point(450,320),1250,1500);
        Require(macro.Apply.IsEnabled && macro.Timeline.Children.Count==3);
        Require(macro.Code.Text.Replace("\r","")=="hold 25 25 75\nwait 175\nswipe 50 50 75 80 250");
        Snapshot("MacroEditor",macro.SurfaceGrid,1000,600);
        Press(macro.UndoStep);
        Require(macro.Code.Text=="hold 25 25 75");
        macro.Code.Text = "tap 30 45\nwait 250";
        macro.AppendStroke(new Point(20,40),new Point(20,40),2000,2100);
        Press(macro.UndoStep);
        Require(macro.Code.Text.Replace("\r","")=="tap 30 45\nwait 250");
        var script = new SequenceDialog(request with { Macro=false },Video);
        script.CaptureArea.Width=600;
        script.CaptureArea.Height=400;
        Snapshot("ScriptEditor",script.SurfaceGrid,1000,600);
        script.Code.Text = "tap 0 100\nswipe 50 40 10 110 50";
        Require(!script.Apply.IsEnabled && script.Status.Text.StartsWith("Dòng 2"));
        script.Code.Text = "tap 10 10\nwait 0";
        Require(!script.Apply.IsEnabled);
        script.Code.Text = "wait 200";
        Require(!script.Apply.IsEnabled);
        script.Code.Text = string.Concat(Enumerable.Repeat("tap 10 20\n",65));
        Require(!script.Apply.IsEnabled);
        script.Code.Text = "tap 100 0\nhold 50 40 140\nwait 120\nswipe 65.25 35 90 50 300";
        Require(script.Apply.IsEnabled);
        var parsedSteps = new System.Collections.Generic.List<TouchStep>();
        Require(TouchStep.Parse(script.Code.Text,parsedSteps)==null && parsedSteps[3].X==6525);
        var transfers = new System.Collections.Generic.List<(GameCommand,int)>();
        Require(request.Submit((c,v)=>{transfers.Add((c,v)); return true;},parsedSteps,2));
        Require(transfers.Count==14 && transfers[0]==(GameCommand.SequenceStart,21) &&
                transfers[^1]==(GameCommand.SequenceApply,(21<<16) | (2<<8) | 4));
        for (int orientation=0; orientation<8; ++orientation) {
            var transform = request with { Orientation=orientation };
            var sample = new Point(.27,.63);
            Require((transform.Transform(transform.Transform(sample),true)-sample).Length < .00001);
        }
        Require(SequenceRequest.Read("12:9:1:5:5:640:480:0,1:40:5000:10000:0:0")?.Steps[0].Code=="tap 50 100");
        Require(SequenceRequest.Read("12:9:1:5:5:640:480:0,0:0:0:0:0:0")==null);
        SequenceRequest? received = null;
        Game.SequenceChanged += r => received = r;
        Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372 !com.demo.app $21:8:2:0:0:600:400:0");
        Require(received?.Token==21 && Game.Package=="com.demo.app");
        Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
        Require(received==null);
        foreach (var button in Game.GestureTools.Children.OfType<System.Windows.Controls.Primitives.ButtonBase>()) {
            Require(System.Windows.Controls.ToolTipService.GetInitialShowDelay(button) == 500);
            Require(System.Windows.Controls.ToolTipService.GetBetweenShowDelay(button) == 0);
            var popup = (System.Windows.Controls.ToolTip)button.ToolTip;
            var card = (GestureGuide)popup.Content;
            card.Play();
            Require(!SystemParameters.ClientAreaAnimation || card.Scene.HasAnimatedProperties);
            card.Stop();
            Require(!card.Scene.HasAnimatedProperties);
        }
        foreach (var tool in Game.GestureTools.Children.OfType<System.Windows.Controls.Button>()) {
            GameCommand? sentTool = null;
            Game.Send = (cmd,_) => sentTool = cmd;
            tool.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent, tool));
            Require(sentTool.HasValue && sentTool.Value == GameCommand.Place + (int)Enum.Parse<GameCommand>((string)tool.Tag));
        }
        Game.Send = null;
        int discardResult = -1;
        Require(!Game.GestureTools.Children.OfType<System.Windows.Controls.Button>()
            .Any(b => (string)b.Tag == "Swipe"));
        const string layout = "MIRRA_GAME 1267 0 143 12 7 4C414C 5A5A5A 687372";
        Game.ApplyState(layout);
        void CheckFooter()
        {
            var save = Game.Edit.TranslatePoint(new Point(),Game);
            var cancel = Game.CancelEdits.TranslatePoint(new Point(),Game);
            Require(Math.Abs(save.Y - cancel.Y) <= 1 && save.X < cancel.X);
            Require(Math.Abs(save.Y + Game.Edit.ActualHeight - Game.ActualHeight) <= 1);
            Require(save.Y >= Game.PanelScroll.ActualHeight);
            Require(System.Windows.Automation.AutomationProperties.GetName(Game.Edit) == "Lưu");
        }
        Theme(true);
        Snapshot("EditorDark",Root,1080,968);
        Snapshot("ResetDark",MirraDialog.ResetLayout("hsr").Preview,448,260);
        Snapshot("CancelDark",MirraDialog.DiscardEdits().Preview,448,260);
        Require(Game.Editing && ((SolidColorBrush)Controls.Background).Color.R < 60);
        Theme(false);
        var editorView = Snapshot("EditorFooter",Root,1080,968);
        CheckFooter();
        Require(Math.Abs(Game.CancelEdits.ActualWidth - Game.Edit.ActualWidth) <= 1 &&
                Game.CancelEdits.ActualHeight == Game.Edit.ActualHeight);
        var reset = MirraDialog.ResetLayout("hsr");
        Snapshot("ResetPrompt",reset.Preview,448,260);
        Require(reset.Cancel.IsDefault && !reset.Accept.IsDefault &&
            reset.Message.Text.Contains("“hsr”") && reset.Accept.Content as string == "Đặt lại");
        var delete = MirraDialog.DeleteLayout("Tên cấu hình dài");
        Snapshot("DeletePrompt",delete.Preview,448,260);
        Require(delete.Cancel.IsDefault && delete.Accept.Content as string == "Xóa cấu hình");
        var notice = MirraDialog.Notice("Hãy chọn tên khác cho cấu hình này.","Tên cấu hình không hợp lệ");
        Snapshot("Notice",notice.Preview,448,260);
        Require(notice.Accept.IsDefault && notice.Cancel.Visibility == Visibility.Collapsed);
        var longNotice = MirraDialog.Notice(string.Concat(Enumerable.Repeat("Thông báo dài. ",100)));
        Snapshot("NoticeLong",longNotice.Backdrop,448,320);
        Require(longNotice.Details.ScrollableHeight > 0 &&
            longNotice.Accept.TranslatePoint(new Point(0,40),longNotice.Backdrop).Y <= 320);
        var prompt = MirraDialog.DiscardEdits();
        Snapshot("CancelPrompt",prompt.Preview,448,260);
        Require(prompt.Details.ScrollableHeight == 0 && reset.Details.ScrollableHeight == 0);
        Require(prompt.Cancel.FocusVisualStyle == prompt.FindResource("RoundedFocus") &&
                prompt.Accept.FocusVisualStyle == prompt.Cancel.FocusVisualStyle);
        var shade = prompt.Backdrop.Background;
        prompt.Backdrop.Background = new ImageBrush(editorView);
        prompt.Backdrop.Children.Insert(0,new System.Windows.Controls.Border { Background = shade });
        Snapshot("CancelOverlay",prompt.Backdrop,1080,968);
        File.WriteAllText("build/dialog-sizes.txt", $"Editor {Game.Edit.RenderSize} / {Game.CancelEdits.RenderSize}, prompt {prompt.Cancel.RenderSize} / {prompt.Accept.RenderSize}, position {prompt.Preview.TranslatePoint(new Point(),prompt.Backdrop)}");
        // Fractional Windows scaling can give one half the extra physical pixel.
        Require(Math.Abs(prompt.Cancel.ActualHeight - 40) <= 1 &&
                Math.Abs(prompt.Cancel.ActualWidth - prompt.Accept.ActualWidth) <= 1);
        var center = prompt.Preview.TranslatePoint(new Point(prompt.Preview.ActualWidth/2,
            prompt.Preview.ActualHeight/2),prompt.Backdrop);
        Require(Math.Abs(center.X - prompt.Backdrop.ActualWidth/2) <= 1 &&
                Math.Abs(center.Y - prompt.Backdrop.ActualHeight/2) <= 1);
        Snapshot("CompactEditor",Root,870,600);
        CheckFooter();
        Require(Game.PanelScroll.ScrollableHeight > 0);
        Game.PanelScroll.ScrollToEnd();
        Root.UpdateLayout();
        Require(Game.PanelScroll.VerticalOffset > 0);
        CheckFooter();
        Game.PanelScroll.ScrollToTop();
        Game.Send = (cmd,_) => sentRail = cmd;
        Press(Game.Edit);
        Require(sentRail == GameCommand.Edit);
        Require(Math.Abs(Game.CancelEdits.ActualWidth - Game.Edit.ActualWidth) <= 1 && Game.Edit.ActualWidth >= 110);
#if DEBUG
        foreach (var create in new Func<MirraDialog>[] {
            MirraDialog.DiscardEdits, () => MirraDialog.ResetLayout("hsr"),
            () => MirraDialog.DeleteLayout("hsr")
        }) {
            foreach (bool accept in new[]{false,true}) {
                var dialog = create();
                dialog.Opacity = 0;
                dialog.ShowActivated = false;
                dialog.Loaded += (_,_) => Dispatcher.InvokeAsync(() => Press(accept ? dialog.Accept : dialog.Cancel));
                Require(dialog.ShowDialog() == accept);
            }
        }
#endif
        Require(Game.CancelEdits.Visibility == Visibility.Visible);
        int prompts = 0;
        Game.ConfirmDiscard = () => ++prompts == 2;
        Game.Send = (cmd, value) => {
            if (cmd == GameCommand.RequestDiscard) discardResult = -2;
            else { Require(cmd == GameCommand.ResolveDiscard); discardResult = value; }
        };
        Press(Game.CancelEdits);
        Require(discardResult == -2);
        Game.ApplyState("MIRRA_GAME 66803 0 143 12 7 4C414C 5A5A5A 687372");
        Require(prompts == 1 && discardResult == 0 && Game.Editing);
        Game.ApplyState(layout);
        Game.ApplyState("MIRRA_GAME 66803 0 143 12 7 4C414C 5A5A5A 687372");
        Require(prompts == 2 && discardResult == 1);
        Game.ConfirmDiscard = null;
        Game.ApplyState(layout);
        void Press(System.Windows.UIElement b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Game.ApplyState("MIRRA_GAME 243 0 143 12 96 4C414C 5A5A5A 687372");
        Require(!Game.Add.IsEnabled && Game.Aim.IsEnabled);
        Snapshot("Controls",Root,1080,1160);
        CheckFooter();
        Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
        Game.Send = null;
        Require(Game.AimLabel=="Alt trái" && Game.Editor.IsEnabled);
        Game.ApplyState("MIRRA_GAME 195 0 128 10 5 4C414C 5A5A5A 687372");
        Require(Game.Aim.IsEnabled && Game.Joystick.IsEnabled);
        Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
        int sent = 0;
        Game.Send = (cmd,i) => { Require(cmd == GameCommand.Select && i == 1); ++sent; };
        Require(Game.Profile.SelectedIndex == 0 && Game.Profile.Text == "ZZZ");
        Game.Profile.SelectedIndex = 1;
        Require(sent == 1);
        Game.ApplyState("MIRRA_GAME 243 1 128 10 5 4C414C 5A5A5A 687372");
        Require(Game.Profile.Text == "hsr");
        Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
        Require(sent == 1 && Game.Profile.SelectedIndex == 0);
        Game.ApplyState("MIRRA_GAME 755 0 128 10 5 4C414C 5A5A5A 687372");
        Require(!Game.Profile.IsEnabled);
        Require(Game.WaitingForKey && !Game.Editor.IsEnabled);
        Game.ApplyState("MIRRA_GAME 8389363 0 128 10 5 4C414C 5A5A5A 687372");
        Require(!Game.Edit.IsEnabled && Game.WaitingForKey);
        Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
        Require(Game.Profile.IsEnabled && Game.Edit.IsEnabled);
#if DEBUG
        System.Threading.Tasks.Task.Run(CheckCast).GetAwaiter().GetResult();
        if (Environment.GetCommandLineArgs().Contains("--preview-picker")) {
            Show();
            UpdateLayout();
            Game.Profile.IsDropDownOpen = true;
            var popup = (System.Windows.Controls.Primitives.Popup) Game.Profile.Template.FindName("PART_Popup",Game.Profile);
            void Capture(string name)
            {
                Dispatcher.Invoke(() => {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                var child = (FrameworkElement)popup.Child;
                Require(popup.IsOpen && child.ActualHeight > 0 && Math.Abs(child.ActualWidth - Game.Profile.ActualWidth) < 1);
                var offset = child.PointToScreen(new Point());
                var relative = Controls.PointFromScreen(offset);
                var surface = new DrawingVisual();
                using (var context = surface.RenderOpen()) {
                    context.DrawRectangle(new VisualBrush(Controls),null,new Rect(0,0,Controls.ActualWidth,Controls.ActualHeight));
                    var bounds = new Rect(-12,-11,child.ActualWidth+24,child.ActualHeight+27);
                    var brush = new VisualBrush(child) { ViewboxUnits=BrushMappingMode.Absolute, Viewbox=bounds };
                    bounds.Offset(relative.X,relative.Y);
                    context.DrawRectangle(brush,null,bounds);
                }
                var result = new RenderTargetBitmap(300,470,96,96,PixelFormats.Pbgra32);
                result.Render(surface);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(result));
                using var file = File.Create("build/"+name+".png");
                encoder.Save(file);
            }
            Capture("Profiles");
            Game.Profile.IsDropDownOpen = false;
            var many = Enumerable.Range(1,12).Select(n => Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(n + " · Cấu hình thử nghiệm")));
            Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C " + string.Join(' ',many));
            Game.Profile.IsDropDownOpen = true;
            Capture("ManyProfiles");
            Game.Profile.IsDropDownOpen = false;
            Hide();
        }
#endif
        Game.ApplyState("MIRRA_GAME 2621683 0 128 10 5 4C414C 5A5A5A !"+AppLayouts.Zzz);
        Require(Game.Package == AppLayouts.Zzz && Game.LayoutName == "ZZZ" && Game.HasSaved && Game.Editing);
        Require(Game.AppLabel.Text == "Zenless Zone Zero" && Game.AppCard.ToolTip == null && Game.AppDetail.Visibility == Visibility.Collapsed);
        Require(AppLayouts.Label("org.example.test_app") == "Test app");
        Snapshot("AppEditor",Root,1000,742);
        CheckFooter();
        Snapshot("AppEditorTall",Root,1000,940);
        CheckFooter();
        Require(Game.KeyboardSwitch.IsChecked == true && Game.KeyboardSwitch.IsEnabled);
        Theme(true);
        Game.ApplyState("MIRRA_GAME 524531 0 128 10 5 4C414C 5A5A5A !"+AppLayouts.Zzz);
        Snapshot("AppEditorDark",Root,1000,742);
        Require(Game.KeyboardSwitch.IsChecked == false);
        Theme(false);
        Game.ApplyState("MIRRA_GAME 786434 0 128 10 5 4C414C 5A5A5A !"+AppLayouts.Zzz);
        Require(Game.Suspended && Game.Editing && !Game.Editor.IsEnabled && Game.Edit.IsEnabled);
        Require(Game.AppDetail.Visibility == Visibility.Visible);
        Game.ApplyState("MIRRA_GAME 2621683 0 128 10 5 4C414C 687372 !"+AppLayouts.Hsr);
        Require(Game.AppLabel.Text == "Honkai: Star Rail" && Game.AppCard.ToolTip == null && Game.AppDetail.Visibility == Visibility.Collapsed);
        Snapshot("HsrEditor",Root,1000,742);
        Game.ApplyState("MIRRA_GAME 524289 0 128 10 5 4C414C 687372 !"+AppLayouts.Hsr);
        Require(!Game.Suspended && Game.Mapping && Game.LayoutName == "hsr" && Game.Profile.Items.Count == 1);
        Game.ApplyState("MIRRA_GAME 262144 0 128 10 0 4C414C 556E6E616D652D31 !");
        Require(Game.Suspended && !Game.KeyboardSwitch.IsEnabled && !RailEdit.IsEnabled);
        File.WriteAllText("build/passed.txt","OK");
    }
}
