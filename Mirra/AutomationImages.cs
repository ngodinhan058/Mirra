using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Mirra;

internal partial class AutomationStudio
{
    byte[]? frame;
    Point? anchor;
    Int32Rect selection;
    static BitmapImage Bitmap(byte[] data)
    {
        using var stream=new MemoryStream(data);
        var image=new BitmapImage();
        image.BeginInit();
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.StreamSource=stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
    void SetFrame(byte[]? data)
    {
        Preview.Source=data==null ? null : Bitmap(data);
        frame=data;
        ImageButtons();
        Region.IsHitTestVisible=data!=null;
        Empty.Visibility=data==null ? Visibility.Visible : Visibility.Collapsed;
        ClearCrop();
    }
    async void Grab(object sender,RoutedEventArgs e)
    {
        if (serial==null) return;
        var device=new AdbAutomation(serial);
        await Work(token=>{
            var data=device.Capture(token);
            using var decoded=AutomationVision.Decode(data);
            return ()=>SetFrame(data);
        });
    }
    async void LoadFrame(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog { Filter="Hình ảnh|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this)!=true) return;
        await OpenFrame(dialog.FileName);
    }
    async void DropImage(object sender,DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: >0 } files)
            await OpenFrame(files[0]);
    }
    async System.Threading.Tasks.Task OpenFrame(string path)
    {
        await Work(token=>{
            if (new FileInfo(path).Length>32000000) throw new InvalidDataException("Ảnh vượt 32 MB.");
            using var image=AutomationVision.Decode(File.ReadAllBytes(path));
            var data=image.ToBytes(".png");
            return ()=>SetFrame(data);
        });
    }
    void ResetCrop(object sender,SizeChangedEventArgs e) => ClearCrop();
    void ClearCrop()
    {
        selection=Int32Rect.Empty;
        anchor=null;
        Box.Visibility=Visibility.Collapsed;
        RegionInfo.Text="Kéo để chọn vùng. Bấm một lần để dùng toàn ảnh.";
    }
    (double scale,double left,double top) Fit(BitmapSource image)
    {
        var scale=Math.Min(Region.ActualWidth/image.PixelWidth,Region.ActualHeight/image.PixelHeight);
        return (scale,(Region.ActualWidth-image.PixelWidth*scale)/2,(Region.ActualHeight-image.PixelHeight*scale)/2);
    }
    Point OnImage(Point p,BitmapSource image)
    {
        var (s,l,t)=Fit(image);
        return new(Math.Clamp((p.X-l)/s,0,image.PixelWidth),Math.Clamp((p.Y-t)/s,0,image.PixelHeight));
    }
    void BeginCrop(object sender,MouseButtonEventArgs e)
    {
        if (Preview.Source is not BitmapSource image) return;
        ClearCrop();
        anchor=OnImage(e.GetPosition(Region),image);
        Region.CaptureMouse();
    }
    void MoveCrop(object sender,MouseEventArgs e)
    {
        if (anchor is not Point start || Preview.Source is not BitmapSource image) return;
        var rect=new Rect(start,OnImage(e.GetPosition(Region),image));
        selection=new Int32Rect((int)rect.X,(int)rect.Y,(int)rect.Width,(int)rect.Height);
        DrawBox(image,selection);
    }
    void DrawBox(BitmapSource image,Int32Rect rect)
    {
        var (s,l,t)=Fit(image);
        Canvas.SetLeft(Box,l+rect.X*s);
        Canvas.SetTop(Box,t+rect.Y*s);
        Box.Width=rect.Width*s;
        Box.Height=rect.Height*s;
        Box.Visibility=Visibility.Visible;
        RegionInfo.Text=$"{rect.Width} × {rect.Height} px  ·  Tâm {(rect.X+.5*rect.Width)*100/image.PixelWidth:0.#}%, {(rect.Y+.5*rect.Height)*100/image.PixelHeight:0.#}%";
    }
    void FinishCrop(object sender,MouseButtonEventArgs e)
    {
        Region.ReleaseMouseCapture();
        anchor=null;
        if (selection.Width<3 || selection.Height<3) ClearCrop();
    }
    byte[] Crop()
    {
        if (frame==null) throw new InvalidOperationException("Hãy chụp hoặc mở ảnh trước.");
        if (selection.IsEmpty) return frame;
        using var image=AutomationVision.Decode(frame);
        using var part=new OpenCvSharp.Mat(image,new OpenCvSharp.Rect(selection.X,selection.Y,selection.Width,selection.Height));
        return part.ToBytes(".png");
    }
    async void ReadText(object sender,RoutedEventArgs e)
    {
        if (frame==null) { Log("Hãy chụp hoặc mở ảnh trước."); return; }
        var data=Crop();
        Log("Đang đọc chữ…");
        await Work(token=>{
            using var vision=new AutomationVision();
            using var image=AutomationVision.Decode(data);
            var text=vision.Read(image).Text;
            return ()=>Log(text.Length==0 ? "Không đọc được chữ." : text);
        });
    }
    void ImageButtons()
    {
        bool has=Samples.SelectedItem is string;
        ReadButton.IsEnabled=AddButton.IsEnabled=frame!=null;
        DeleteButton.IsEnabled=has;
        TryButton.IsEnabled=has && frame!=null;
        SampleHint.Visibility=has ? Visibility.Collapsed : Visibility.Visible;
    }
    void UpdateSamples(string? name=null)
    {
        Samples.ItemsSource=project.Images.Keys.ToArray();
        Samples.SelectedItem=name ?? project.Images.Keys.FirstOrDefault();
    }
    void ShowSample(object sender,SelectionChangedEventArgs e)
    {
        ImageButtons();
        Thumb.Source=Samples.SelectedItem is string key ? Bitmap(project.Images[key]) : null;
    }
    void AddSample(object sender,RoutedEventArgs e)
    {
        try {
            var key=SampleName.Text.Trim();
            if (key.Length==0 || project.Images.ContainsKey(key)) { Log("Nhập tên ảnh mới, không trùng."); return; }
            var sample=Crop();
            if (sample.Length+project.Images.Values.Sum(b=>b.Length)>22000000) { Log("Tổng ảnh mẫu vượt 22 MB."); return; }
            project.Images.Add(key,sample);
            UpdateSamples(key);
            Log("Đã thêm ảnh mẫu “"+key+"”.");
        } catch (Exception error) { Log(error.Message); }
    }
    void DeleteSample(object sender,RoutedEventArgs e)
    {
        if (Samples.SelectedItem is not string key) return;
        if (MessageBox.Show(this,"Xóa mẫu “"+key+"” khỏi kịch bản?","Ảnh mẫu",MessageBoxButton.YesNo)!=MessageBoxResult.Yes) return;
        project.Images.Remove(key);
        UpdateSamples();
    }
    async void TrySample(object sender,RoutedEventArgs e)
    {
        if (frame==null || Samples.SelectedItem is not string key) { Log("Cần có ảnh màn hình và mẫu đã chọn."); return; }
        var data=frame;
        var sample=project.Images[key];
        ClearCrop();
        await Work(token=>{
            using var image=AutomationVision.Decode(data);
            var hit=AutomationVision.Find(image,sample,90);
            using var template=AutomationVision.Decode(sample);
            int w=template.Width,h=template.Height;
            return ()=>{
                if (hit==null) { Log("Không thấy mẫu ở ngưỡng 90%."); return; }
                var preview=(BitmapSource)Preview.Source;
                selection=new Int32Rect((int)Math.Round(hit.x*preview.PixelWidth/100-w*.5),
                    (int)Math.Round(hit.y*preview.PixelHeight/100-h*.5),w,h);
                DrawBox(preview,selection);
                Log($"Độ khớp {hit.score:0.#}%  ·  Tâm {hit.x:0.#}%, {hit.y:0.#}%");
            };
        });
    }
}
