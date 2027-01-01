using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenCvSharp;

namespace Mirra;

internal partial class AutomationStudio
{
    class RecordedDevice(byte[] png) : IAutomationDevice
    {
        public List<string> Commands = new();
        public byte[] Capture(CancellationToken token) => png;
        public void Input(string[] args,CancellationToken token) => Commands.Add(string.Join(" ",args));
    }

    internal static void Checks(string[] args)
    {
        void Log(string msg) => File.AppendAllText("automation-checks.txt",msg+"\n");
        void Require(bool ok,[System.Runtime.CompilerServices.CallerLineNumber]int line=0)
        { if (!ok) throw new Exception("Check failed at line " + line); }
        var window=new AutomationStudio(true);
        var root=(FrameworkElement)window.Content;
        void Snapshot(string name,int width=1180,int height=750) {
            root.Measure(new System.Windows.Size(width,height));
            root.Arrange(new System.Windows.Rect(0,0,width,height));
            root.UpdateLayout();
            var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var file=File.Create(name+".png");
            encoder.Save(file);
        }
        Snapshot("blueprint");
        window.SelectBlock(window.project.Nodes[1]);
        Palette.Apply(true);
        Snapshot("narrow",860,530);
        window.TogglePanels(window,new());
        Snapshot("focus",860,530);
        Require(window.Viewport.ActualWidth>740);
        window.TogglePanels(window,new());
        Palette.Apply(false);
        window.SelectTab(window.CodeTab);
        Snapshot("typescript");
        window.Code.CaretOffset=window.Code.Text.Length;
        var insert=(System.Windows.Controls.Button)window.Snippets.Children[0];
        insert.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Require(window.Code.Text.Contains("tap(50, 50);"));
        window.SelectTab(window.VisionTab);
        Snapshot("empty");
        using var image=new Mat(300,600,MatType.CV_8UC3,Scalar.White);
        Cv2.PutText(image,"MIRRA TEST",new OpenCvSharp.Point(70,172),HersheyFonts.HersheySimplex,2,Scalar.Black,4);
        using var template=new Mat(image,new OpenCvSharp.Rect(50,90,430,100));
        var sample=template.ToBytes(".png");
        var png=image.ToBytes(".png");
        var p=window.project;
        p.Images.Add("nut",sample);
        window.SetFrame(png);
        window.UpdateSamples();
        window.SelectTab(window.VisionTab);
        Palette.Apply(true);
        Snapshot("vision");
        using var vision=new AutomationVision();
        var text=vision.Read(image,"MIRRA TEST");
        Log(text.ToString());
        Require(text.Match!=null);
        using (var vietnamese=new System.Drawing.Bitmap(520,140)) {
            using var drawing=System.Drawing.Graphics.FromImage(vietnamese);
            drawing.Clear(System.Drawing.Color.White);
            using var font=new System.Drawing.Font("Arial",40);
            drawing.DrawString("Đồng ý",font,System.Drawing.Brushes.Black,70,25);
            using var encoded=new MemoryStream();
            vietnamese.Save(encoded,System.Drawing.Imaging.ImageFormat.Png);
            using var letters=AutomationVision.Decode(encoded.ToArray());
            var label=vision.Read(letters,"Đồng ý");
            Log(label.ToString());
            Require(label.Match!=null);
        }
        var hit=AutomationVision.Find(image,sample,90);
        Log(hit!.ToString());
        Require(Math.Abs(hit.x-44.167)<.01);
        var phone=new RecordedDevice(png);
        p.Nodes[1].Kind=Operation.Image;
        p.Nodes[1].Value="nut";
        p.Nodes[2].Kind=Operation.Match;
        p.Nodes[3].Next=null;
        p.Nodes[3].Duration="1";
        p.Script="""
            const hit: {x: number, y: number} | null = findImage("nut");
            if (hit) tap(hit.x,hit.y);
            const label = findText("MIRRA");
            if (!label) throw Error("Missing label");
            log(ocr());
            wait(2);
            hold(10,20,30);
            swipe(0,0,100,100,40);
            """;
        p.Save(Path.GetFullPath("check.mirra.json"));
        p=AutomationProject.Load("check.mirra.json");
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var run=new AutomationRun(p,phone,cts.Token,Log);
        run.Blueprint();
        Require(phone.Commands.Single()=="tap 265 140");
        p.Nodes[1].Kind=Operation.Text;
        p.Nodes[1].Value="absent";
        run.Blueprint();
        Require(phone.Commands.Count==1);
        run.Script();
        Require(phone.Commands.Skip(1).SequenceEqual(["tap 265 140","swipe 60 60 60 60 30","swipe 0 0 599 299 40"]));
        bool failed=false;
        try { AutomationRun.Compile("const n: number = ;",cts.Token); }
        catch (ArgumentException) { failed=true; }
        Require(failed);
        using var stop=new CancellationTokenSource();
        p.Script="wait(30000); tap(12,12)";
        using var cancel=new AutomationRun(p,phone,stop.Token,Log);
        stop.CancelAfter(250);
        try { cancel.Script(); throw new Exception("Did not cancel"); }
        catch (Exception) when (stop.IsCancellationRequested && phone.Commands.Count==4) { }
#if DEBUG
        if (args.Contains("--avd")) {
            var emulator=new AdbAutomation("emulator-5580");
            var screen=emulator.Capture(cts.Token);
            File.WriteAllBytes("emulator.png",screen);
            using var deviceFrame=AutomationVision.Decode(screen);
            Log(vision.Read(deviceFrame).Text);
            using var tile=new Mat(deviceFrame,new OpenCvSharp.Rect(0,0,deviceFrame.Width,160));
            p.Images["bar"]=tile.ToBytes(".png");
            p.Script="""
                const bar = findImage("bar", 85);
                if (!bar) throw Error("status bar");
                log("Found bar at " + bar.y);
                swipe(50, 0, 50, 80, 360);
                wait(700);
                log(ocr());
                """;
            using var live=new AutomationRun(p,emulator,cts.Token,Log);
            live.Script();
            File.WriteAllBytes("after.png",emulator.Capture(cts.Token));
        }
#endif
        Log("PASS");
    }
}
