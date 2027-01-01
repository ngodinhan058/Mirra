#if DEBUG
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mirra;

public partial class MainWindow
{
    static void PreviewGuides()
    {
        var app = new Application();
        var w = new MainWindow(true) { Title = "Mirra · Gesture guides", Height = 810 };
        w.Home.Visibility = Visibility.Collapsed;
        w.Player.Visibility = Visibility.Visible;
        w.DeviceName.Text = "Mirra";
        w.LoadingText.Text = "Xem thử hướng dẫn";
        w.sessionSerial = "sample";
        w.Game.Send = null;
        w.Game.ApplyState("MIRRA_GAME 243 0 128 10 5 4C414C 5A5A5A 687372");
        var elapsed = Stopwatch.StartNew();
        File.WriteAllText("hover.txt", "");
        foreach (var button in w.Game.GestureTools.Children.OfType<ButtonBase>()) {
            var tip = (ToolTip)button.ToolTip;
            var card = (GestureGuide)tip.Content;
            void Note(string text) => File.AppendAllText("hover.txt", $"{elapsed.ElapsedMilliseconds} {button.Tag} {text}\n");
            button.MouseEnter += (_,_) => Note("enter");
            button.MouseLeave += (_,_) => Note("leave");
            tip.Opened += (_,_) => Note($"opened animated={card.Scene.HasAnimatedProperties}");
            tip.Closed += (_,_) => Note($"closed animated={card.Scene.HasAnimatedProperties}");
        }
        w.Loaded += async (_,_) => {
            await System.Threading.Tasks.Task.Delay(75000);
            w.Close();
        };
        app.Run(w);
    }

    // Export the same native WPF drawings at deterministic times. No device needed.
    static void ExportGuideVideos()
    {
        _ = new Application();
        var window = new MainWindow(true);
        Directory.CreateDirectory("guides");
        var names = new[] { "Diem-cham", "WASD", "Goc-nhin", "Chuot-trai", "Chuot-phai", "Phim-nhin", "Cham-doi", "Lien-cham",
                            "Nhan-lau", "Khoa-giu", "Khi-tha", "Chuoi-cham" };
        int index = 0;
        foreach (var button in window.Game.GestureTools.Children.OfType<ButtonBase>()) {
            var guide = (GestureGuide)((ToolTip)button.ToolTip).Content;
            string path = $"guides/{index+1:00}-{names[index++]}";
            guide.Measure(new Size(320,300));
            var height = guide.DesiredSize.Height;
            if (height > 278) throw new InvalidOperationException("Guide exceeds frame");
            guide.Arrange(new Rect(0,0,320,height));
            guide.UpdateLayout();
            const int width = 720, pixels = 600, fps = 30;
            var buffer = new byte[width*pixels*4];
            using var encoder = Process.Start(new ProcessStartInfo("ffmpeg.exe",
                $"-hide_banner -loglevel error -y -f rawvideo -pixel_format bgra -video_size {width}x{pixels} " +
                $"-framerate {fps} -i pipe:0 -an -c:v libx264 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart {path}.mp4") {
                CreateNoWindow=true, UseShellExecute=false, RedirectStandardInput=true
            })!;
            using (var stream = encoder.StandardInput.BaseStream) {
                for (int i=0; i<fps*GestureScene.Seconds; ++i) {
                    guide.Scene.SetValue(GestureScene.TimeProperty, (double)i / fps);
                    guide.UpdateLayout();
                    var frame = new DrawingVisual();
                    using (var dc = frame.RenderOpen()) {
                        dc.DrawRectangle(GestureScene.Ink(0xE9EDFC),null,new Rect(0,0,360,300));
                        dc.DrawRectangle(new VisualBrush(guide),null,new Rect(20,(300-height)/2,320,height));
                    }
                    var bitmap = new RenderTargetBitmap(width,pixels,192,192,PixelFormats.Pbgra32);
                    bitmap.Render(frame);
                    if (i == 33) {
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(bitmap));
                        using var file = File.Create(path+".png");
                        png.Save(file);
                    }
                    bitmap.CopyPixels(buffer, width*4, 0);
                    stream.Write(buffer);
                    bitmap.Clear();
                }
            }
            encoder.WaitForExit();
            if (encoder.ExitCode != 0) throw new IOException("Failed to encode " + path);
        }
    }
}
#endif
