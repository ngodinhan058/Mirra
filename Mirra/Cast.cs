using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Mirra;

public partial class MainWindow
{
    CancellationTokenSource? castSession;
    enum CastStep { Network, SecureChannel, Verify, Pair, FirstFrame, Streaming }
    const string CastHelp = "Chỉ truyền hình ảnh. Xác nhận trên điện thoại mỗi phiên. Khi dùng chia sẻ mạng USB, Windows có thể sử dụng dữ liệu di động.";

    void OpenCast(object sender,RoutedEventArgs e)
    {
        CastCode.Clear();
        CastPin.Clear();
        CastStatus.Text = CastHelp;
        Page(CastPage,"Xem không cần ADB");
        StartDiscovery();
        if (CastCode.Text.Length == 0) CastCode.Focus();
    }

    void EndCast(object sender,RoutedEventArgs e) => CancelCast();

    void CancelCast()
    {
        StopDiscovery();
        var active = castSession;
        castSession = null;
        active?.Cancel();
        CastPin.Clear();
        CastConnect.IsEnabled = true;
        CastFields.IsEnabled = true;
        CastImage.Source = null;
        if (CastStage.Visibility == Visibility.Visible) {
            CastStage.Visibility = Visibility.Collapsed;
            Home.Visibility = Visibility.Visible;
        }
    }

    static bool PrivateAddress(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168));
    }

    static string CastProblem(CastStep step, Exception error, bool paired)
    {
        if (step == CastStep.Network) {
            if (error is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
                return "Điện thoại từ chối kết nối. Kiểm tra IP và mở phiên Chia sẻ màn hình mới trên điện thoại.";
            return "Chưa kết nối được tới IP này. Kiểm tra IP hiện tại, dùng cùng Wi-Fi và tránh mạng khách chặn các thiết bị liên lạc với nhau. Chưa gửi PIN.";
        }
        if (step == CastStep.SecureChannel)
            return error is AuthenticationException ? (paired
                ? "Không xác minh được điện thoại đã ghép. Kiểm tra IP. Nếu vừa cập nhật APK, dùng mã máy mới và PIN để ghép lại."
                : "Không xác minh được điện thoại. Kiểm tra mã máy và tạo phiên mới. Chưa gửi PIN.")
                : "Chưa mở được kênh bảo mật. Chưa gửi PIN. Nếu đang dùng Mirra USB 1.5 trở xuống, hãy cập nhật lên 1.5.1 rồi tạo phiên mới.";
        if (step == CastStep.Verify) return paired
            ? "Điện thoại chưa chấp nhận máy tính đã ghép. Tạo phiên mới và thử lại bằng PIN."
            : "Điện thoại chưa xác nhận PIN. Tạo phiên mới rồi nhập đủ 8 chữ số trước khi mã hết hạn.";
        if (step == CastStep.Pair) return "Chưa lưu được ghép nối. Kiểm tra quyền ghi trên Windows hoặc tắt Ghi nhớ máy tính này rồi thử lại.";
        if (step == CastStep.FirstFrame) return "Đã xác minh thành công nhưng chưa nhận được hình. Mở khóa điện thoại rồi thử chia sẻ toàn bộ màn hình.";
        return "Phiên chia sẻ đã kết thúc.";
    }

    async void ConnectCast(object sender,RoutedEventArgs e)
    {
        if (castSession != null || session != null) return;
        string code = CastCode.Text.Trim(), pin = CastPin.Password;
        if (!IPAddress.TryParse(CastAddress.Text.Trim(),out var ip) || !PrivateAddress(ip)) {
            CastStatus.Text = "Nhập địa chỉ IPv4 đang hiện trong Mirra USB trên điện thoại.";
            return;
        }
        // Broadcast discovery is optional. With a manual address, verify the full
        // pinned certificate before presenting the saved credential or a new PIN.
        var saved = !preview ? TrustedPhone.Load() : null;
        if (saved != null && (code.Length == 0 || saved.MatchesCode(code))) {
            if (pin.Length == 0) {
                await RunCast(ip,"","",saved);
                return;
            }
            code = saved.Code;
        } else saved = null;
        if (code.Length != 16 || !code.All(Uri.IsHexDigit) || pin.Length != 8 || !pin.All(char.IsAsciiDigit)) {
            CastStatus.Text = "Lần đầu, nhập mã máy 16 ký tự và PIN 8 chữ số đang hiện trên điện thoại.";
            return;
        }
        await RunCast(ip,code,pin,saved);
    }

    async Task RunCast(IPAddress ip,string code,string pin,TrustedPhone? saved)
    {
        if (castSession != null || session != null || quitting) return;
        using var active = new CancellationTokenSource();
        StopDiscovery();
        DiscoveryLabel.Text = "Đang kết nối tới " + ip;
        Nearby.Children.Clear();
        castSession = active;
        CastPin.Clear();
        CastConnect.IsEnabled = false;
        CastFields.IsEnabled = false;
        CastStep step = CastStep.Network;
        bool paired = saved != null && pin.Length == 0;
        CastStatus.Text = "Đang mở kết nối tới điện thoại…";
        try {
            await Task.Run(() => ReceiveCast(ip,CastPort,code,pin,async frame => {
                await Dispatcher.InvokeAsync(() => {
                    if (castSession != active) return;
                    if (CastStage.Visibility != Visibility.Visible) {
                        Overlay.Visibility = Home.Visibility = Visibility.Collapsed;
                        CastPage.Visibility = Visibility.Collapsed;
                        CastStage.Visibility = Visibility.Visible;
                    }
                    CastImage.Source = frame;
                });
            },active.Token,saved,phone => phone.Save(),stage => {
                step = stage;
                Dispatcher.InvokeAsync(() => {
                    if (castSession != active) return;
                    CastStatus.Text = stage switch {
                        CastStep.SecureChannel => "Đã kết nối. Đang kiểm tra mã máy…",
                        CastStep.Verify => paired ? "Đang xác minh máy tính đã ghép…" : "Đang xác minh PIN…",
                        CastStep.Pair => "Đang lưu ghép nối…",
                        _ => "Đã xác minh. Đang chờ hình ảnh…"
                    };
                });
            }));
        }
        catch (Exception error) {
            if (castSession != active || quitting) return;
            bool connected = CastStage.IsVisible;
            CancelCast();
            DiscoveryLabel.Text = step == CastStep.Network ? "Chưa tới được điện thoại" : "Đã ngắt kết nối tới " + ip;
            if (!connected) CastStatus.Text = CastProblem(step,error,paired);
        }
        finally { if (castSession == active) CancelCast(); }
    }

    // After enrollment pin the complete certificate digest, including on a new IP.
    static async Task ReceiveCast(IPAddress ip,int port,string code,string pin,
                                  Func<BitmapSource,Task> show,CancellationToken token,
                                  TrustedPhone? saved = null, Action<TrustedPhone>? enroll = null,
                                  Action<CastStep>? progress = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(7));
        using var socket = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await socket.ConnectAsync(ip,port,timeout.Token);
        progress?.Invoke(CastStep.SecureChannel);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var tls = new SslStream(socket.GetStream(),false,(_,cert,_,_) => {
            if (cert == null) return false;
            var fingerprint = cert.GetCertHash(HashAlgorithmName.SHA256);
            return saved != null ? CryptographicOperations.FixedTimeEquals(saved.Certificate,fingerprint)
                : Convert.ToHexString(fingerprint,0,8).Equals(code,StringComparison.OrdinalIgnoreCase);
        });
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
            TargetHost = ip.ToString(), EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
        },timeout.Token);
        progress?.Invoke(CastStep.Verify);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        bool resume = saved != null && pin.Length == 0;
        if (resume) {
            await tls.WriteAsync(new byte[]{0x80},timeout.Token);
            await tls.WriteAsync(saved!.Credential,timeout.Token);
        } else await tls.WriteAsync(Encoding.ASCII.GetBytes(pin),timeout.Token);
        byte[] header = new byte[4];
        await tls.ReadExactlyAsync(header.AsMemory(0,1),timeout.Token);
        if (header[0] == 2 && !resume && enroll != null) {
            progress?.Invoke(CastStep.Pair);
            var credential = new byte[32];
            await tls.ReadExactlyAsync(credential,timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            enroll(new TrustedPhone(tls.RemoteCertificate!.GetCertHash(HashAlgorithmName.SHA256),credential));
            await tls.WriteAsync(new byte[]{2},timeout.Token);
        } else if (header[0] != 1) throw new IOException();
        progress?.Invoke(CastStep.FirstFrame);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var heartbeat = Heartbeat(tls,timeout);
        bool received = false;
        try {
            while (true) {
                if (received) timeout.CancelAfter(TimeSpan.FromSeconds(12));
                await tls.ReadExactlyAsync(header,timeout.Token);
                int length = BinaryPrimitives.ReadInt32BigEndian(header);
                if (length == 0) continue;
                if (length is < 4 or > 2097152) throw new InvalidDataException();
                var jpeg = new byte[length];
                await tls.ReadExactlyAsync(jpeg,timeout.Token);
                using var image = new MemoryStream(jpeg,false);
                var decoder = new JpegBitmapDecoder(image,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
                var frame = decoder.Frames[0];
                if (frame.PixelWidth > 1280 || frame.PixelHeight > 1280) throw new InvalidDataException();
                frame.Freeze();
                if (!received) progress?.Invoke(CastStep.Streaming);
                received = true;
                await show(frame);
            }
        }
        finally {
            timeout.Cancel();
            await heartbeat;
        }
    }

    static async Task Heartbeat(SslStream ssl,CancellationTokenSource session)
    {
        try {
            byte[] signal = {1};
            while (true) {
                await Task.Delay(2500,session.Token);
                await ssl.WriteAsync(signal,session.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { session.Cancel(); }
    }
}
