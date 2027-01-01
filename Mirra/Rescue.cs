using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Mirra;

public partial class MainWindow
{
    CancellationTokenSource? rescueSession;
    byte[]? pendingGesture;
    Point? gestureStart;
    long gestureTime;

    static ECDsa RescueIdentity()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mirra");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir,"usb-identity.dat");
        var identity = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try {
            if (File.Exists(file)) {
                byte[] key = ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
                try { identity.ImportPkcs8PrivateKey(key,out _); }
                finally { CryptographicOperations.ZeroMemory(key); }
            } else {
                byte[] key = identity.ExportPkcs8PrivateKey();
                try {
                    File.WriteAllBytes(file+".tmp",ProtectedData.Protect(key,null,DataProtectionScope.CurrentUser));
                    File.Move(file+".tmp",file);
                } finally { CryptographicOperations.ZeroMemory(key); }
            }
            return identity;
        } catch { identity.Dispose(); throw; }
    }

    static byte[] RescueProof(ECDsa identity,byte[] challenge)
    {
        if (challenge.Length!=32) throw new InvalidDataException("Sai định dạng yêu cầu ghép.");
        var key=identity.ExportSubjectPublicKeyInfo();
        var signature=identity.SignData(challenge,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence);
        var proof=new byte[3+key.Length+signature.Length];
        proof[0]=1;
        BinaryPrimitives.WriteUInt16BigEndian(proof.AsSpan(1),(ushort)key.Length);
        key.CopyTo(proof,3);
        signature.CopyTo(proof,3+key.Length);
        return proof;
    }
    void OpenRescue(object sender,RoutedEventArgs args)
    {
        RescueStatus.Text="Chưa kết nối · Chỉ dùng máy tính bạn tin cậy.";
        Page(RescuePage,"Cứu hộ USB");
    }

    async void StartRescue(object sender,RoutedEventArgs args)
    {
        if (rescueSession!=null) { CancelRescue(); return; }
        if (session!=null || castSession!=null || installing || quitting) return;
        using var stop = new CancellationTokenSource();
        rescueSession=stop;
        RescueStart.Content="Dừng kết nối";
        RescueStatus.Text="Đang kiểm tra kết nối USB…";
        var token=stop.Token;
        string? failure=null;
        try {
            while (scanning) await Task.Delay(100,token);
            // Keep the server running when it has unrelated devices or sessions.
            if (devices.Count>1 || (phone!=null && (phone.Model!="Pixel 6 Pro" && phone.Serial!=prefs.AutoSerial))) {
                throw new IOException("Hãy ngắt các thiết bị khác và chỉ cắm Pixel.");
            }
            if (phone!=null && File.Exists(Engine.Binary("adb.exe"))) {
                string[] rows=(await Engine.Adb(5,"devices")).Split('\n',StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (rows.Length!=2 || !rows[1].StartsWith(phone.Serial+"\t",StringComparison.Ordinal))
                    throw new IOException("Danh sách kết nối ADB đã thay đổi. Ngắt các máy khác rồi thử lại.");
                token.ThrowIfCancellationRequested();
                autoOpen.Mark(phone.Serial);
                await Engine.Adb(6,"kill-server");
            }
            token.ThrowIfCancellationRequested();
            string? serial=phone?.Serial ?? prefs.AutoSerial;
            RescueStatus.Text="Đang chuyển Pixel sang chế độ phụ kiện…";
            Interlocked.Exchange(ref pendingGesture,null);
            await Task.Run(() => RescueLoop(serial,stop),token);
        } catch (OperationCanceledException) {}
        catch (Exception ex) {
            if (!token.IsCancellationRequested) failure=ex.Message;
        }
        finally {
            rescueSession=null;
            ClearRescueView();
            RescueStart.Content="Kết nối qua cáp";
            RescueStart.IsEnabled=true;
            RescueButton.IsEnabled=!installing && session==null;
            if (failure!=null && !quitting && IsVisible) {
                Page(RescuePage,"Cứu hộ USB");
                RescueStatus.Text=failure;
            } else RescueStatus.Text="Đã dừng cứu hộ.";
        }
    }

    void RescueLoop(string? serial, CancellationTokenSource source)
    {
        var token=source.Token;
        token.ThrowIfCancellationRequested();
        using var identity=RescueIdentity();
        string code=Convert.ToHexString(SHA256.HashData(identity.ExportSubjectPublicKeyInfo()))[..12];
        using var usb=new UsbCable();
        usb.Connect(serial,token);
        void Status(string value) => Dispatcher.BeginInvoke(() => {
            if (rescueSession==source && !token.IsCancellationRequested) RescueStatus.Text=value;
        });
        Status("Mở Mirra USB trên Pixel và cho phép dùng phụ kiện.");
        var hello=usb.Read(token,100);
        if (hello.Kind!=1) throw new IOException("Không nhận được yêu cầu xác minh.");
        usb.Send(RescueProof(identity,hello.Data));
        Status("Mã máy tính   "+code+"   ·   Chờ bạn xác nhận trên Pixel.");
        long lastFrame=0;
        try {
            while (true) {
                var packet=usb.Read(token,9);
                token.ThrowIfCancellationRequested();
                if (packet.Kind==5) throw new IOException("Pixel đã ghép với máy tính khác.");
                if (packet.Kind==3) {
                    using var input=new MemoryStream(packet.Data,false);
                    var decoder=new JpegBitmapDecoder(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
                    var frame=decoder.Frames[0];
                    if (frame.PixelWidth>1280 || frame.PixelHeight>1280) throw new IOException("Ảnh vượt kích thước cứu hộ.");
                    var image=new System.Windows.Media.Imaging.WriteableBitmap(frame);
                    image.Freeze();
                    Dispatcher.InvokeAsync(() => {
                        if (rescueSession!=source || token.IsCancellationRequested) return;
                        if (RescueStage.Visibility!=Visibility.Visible) {
                            Overlay.Visibility=Home.Visibility=RescuePage.Visibility=Visibility.Collapsed;
                            RescueStage.Visibility=Visibility.Visible;
                        }
                        RescueImage.Source=image;
                    }).Task.Wait(token);
                    lastFrame=Environment.TickCount64;
                } else if (packet.Kind!=2 && packet.Kind!=4) throw new IOException("Không nhận ra dữ liệu cứu hộ.");
                int wait=packet.Kind==2 ? 350 : 60;
                while (pendingGesture==null && Environment.TickCount64-lastFrame<600) {
                    if (token.WaitHandle.WaitOne(40)) token.ThrowIfCancellationRequested();
                }
                if (token.WaitHandle.WaitOne(wait)) token.ThrowIfCancellationRequested();
                usb.Send(Interlocked.Exchange(ref pendingGesture,null) ?? new byte[]{3});
            }
        } finally {
            try { usb.Send(new byte[]{0}); } catch (IOException) {}
        }
    }

    void ClearRescueView()
    {
        if (RescueImage.IsMouseCaptured) RescueImage.ReleaseMouseCapture();
        gestureStart=null;
        RescueImage.Source=null;
        if (RescueStage.Visibility==Visibility.Visible) {
            RescueStage.Visibility=Visibility.Collapsed;
            Home.Visibility=Visibility.Visible;
        }
    }
    void CancelRescue()
    {
        if (rescueSession==null) return;
        rescueSession.Cancel();
        RescueStart.IsEnabled=false;
        ClearRescueView();
    }
    void StopRescue(object sender,RoutedEventArgs e) => CancelRescue();
    void RescueHome(object sender,RoutedEventArgs e) => Interlocked.Exchange(ref pendingGesture,new byte[]{7});
    void RescueBack(object sender,RoutedEventArgs e) => Interlocked.Exchange(ref pendingGesture,new byte[]{6});
    void RescueDown(object sender,MouseButtonEventArgs e)
    {
        gestureStart=e.GetPosition(RescueImage);
        gestureTime=Environment.TickCount64;
        RescueImage.CaptureMouse();
    }
    void RescueUp(object sender,MouseButtonEventArgs e)
    {
        if (gestureStart is not Point start) return;
        gestureStart=null;
        RescueImage.ReleaseMouseCapture();
        var end=e.GetPosition(RescueImage);
        double w=RescueImage.ActualWidth,h=RescueImage.ActualHeight;
        if (w<1 || h<1 || end.X<0 || end.X>w || end.Y<0 || end.Y>h) return;
        byte[] command=new byte[11]; command[0]=5;
        void Put(int i,double value) => BinaryPrimitives.WriteUInt16BigEndian(command.AsSpan(i),(ushort)Math.Clamp(value,0,65535));
        Put(1,65535*start.X/w); Put(3,65535*start.Y/h);
        Put(5,65535*end.X/w); Put(7,65535*end.Y/h);
        Put(9,Math.Clamp(Environment.TickCount64-gestureTime,60,1200));
        Interlocked.Exchange(ref pendingGesture,command);
    }
}
