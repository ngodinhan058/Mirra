#if DEBUG
using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mirra;
public partial class MainWindow
{
    // An ephemeral loopback peer exercises the same TLS and JPEG receiver as the UI.
    static async Task CheckCast()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Mirra Test",key,HashAlgorithmName.SHA256);
        using var temporary = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddMinutes(5));
        // Schannel requires a key container. The default loader deletes it on disposal.
        using var cert = X509CertificateLoader.LoadPkcs12(temporary.Export(X509ContentType.Pfx),null);
        string code = Convert.ToHexString(cert.GetCertHash(HashAlgorithmName.SHA256),0,8);
        const string pin = "02345678";
        using var jpeg = new MemoryStream();
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(80,160,96,96,PixelFormats.Bgr24,null,new byte[80*160*3],240)));
        encoder.Save(jpeg);
        byte[] token = RandomNumberGenerator.GetBytes(32);
        TrustedPhone? paired = null;
        if (File.Exists("build/pairing-fixture.bin")) {
            byte[] fixture = File.ReadAllBytes("build/pairing-fixture.bin");
            var sample = new TrustedPhone(new byte[32],fixture[..32]);
            byte[] response = Encoding.ASCII.GetBytes("MIRRA/1 HERE 0123456789ABCDEF0123456789ABCDEF");
            if (!sample.Recognizes(response,fixture[32..])) throw new InvalidOperationException("Android response not recognized");
            fixture[^1] ^= 1;
            if (sample.Recognizes(response,fixture[32..])) throw new InvalidOperationException("Malformed response accepted");
        }
        foreach (string mode in new[]{"legacy","enroll","resume","saved-pin","wrong-code","wrong-cert","wrong-saved-pin-cert"}) {
            bool valid = !mode.StartsWith("wrong-");
            var saved = mode is "resume" or "saved-pin" ? paired : mode is "wrong-cert" or "wrong-saved-pin-cert"
                ? new TrustedPhone(new byte[32],token) : null;
            bool resume = mode is "resume" or "wrong-cert";
            if (mode == "saved-pin" && (paired == null || !paired.MatchesCode(code.ToLowerInvariant()))) throw new InvalidOperationException();
            using var server = new TcpListener(IPAddress.Loopback,0);
            server.Start();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            int frames = 0;
            bool rejected = false;
            var receive = ReceiveCast(IPAddress.Loopback,((IPEndPoint)server.LocalEndpoint).Port,
                saved != null || valid ? code : (code[0] == '0' ? "1" : "0") + code[1..],resume ? "" : pin,frame => {
                    if (!frame.IsFrozen || frame.PixelWidth != 80 || frame.PixelHeight != 160) throw new InvalidDataException();
                    frames++;
                    return Task.CompletedTask;
                },limit.Token,saved,viewer => paired = TrustedPhone.Unprotect(viewer.Protect()));
            using var socket = await server.AcceptTcpClientAsync(limit.Token);
            using var stream = new SslStream(socket.GetStream());
            try {
                await stream.AuthenticateAsServerAsync(cert);
                var bytes = new byte[resume ? 33 : 8];
                await stream.ReadExactlyAsync(bytes,limit.Token);
                if (!valid || (!resume ? Encoding.ASCII.GetString(bytes) != pin
                    : bytes[0] != 0x80 || !bytes.AsSpan(1).SequenceEqual(token))) throw new InvalidOperationException("Unexpected credentials");
                byte[] headers = new byte[9]; // PIN acknowledged, keepalive, JPEG length.
                headers[0] = 1;
                BinaryPrimitives.WriteInt32BigEndian(headers.AsSpan(5),(int)jpeg.Length);
                if (mode == "enroll") {
                    await stream.WriteAsync(new byte[]{2},limit.Token);
                    await stream.WriteAsync(token,limit.Token);
                    await stream.ReadExactlyAsync(bytes.AsMemory(0,1),limit.Token);
                    if (bytes[0] != 2 || paired == null) throw new InvalidOperationException("Not paired");
                }
                await stream.WriteAsync(headers.AsMemory(mode == "enroll" ? 1 : 0),limit.Token);
                await stream.WriteAsync(jpeg.ToArray(),limit.Token);
                await stream.ReadExactlyAsync(bytes.AsMemory(0,1),limit.Token);
                if (bytes[0] != 1) throw new InvalidOperationException();
                stream.Close();
            }
            catch (Exception e) when (!valid && (e is IOException || e is AuthenticationException)) { }
            try { await receive; }
            catch (AuthenticationException) when (!valid) { rejected = true; }
            catch (IOException) when (valid) { }
            if (limit.IsCancellationRequested || frames != (valid ? 1 : 0) || rejected == valid)
                throw new InvalidOperationException("Cast pairing check");
        }
        if (!CastProblem(CastStep.Network,new TimeoutException(),false).Contains("Chưa gửi PIN")
            || !CastProblem(CastStep.FirstFrame,new TimeoutException(),false).Contains("Đã xác minh"))
            throw new InvalidOperationException("Cast stage reporting");
        File.WriteAllText("build/cast-checked.txt","PASS: PIN, DPAPI enrollment, reconnect with and without PIN, wrong certificate rejected, heartbeat, JPEG and disconnect");
    }
}
#endif
