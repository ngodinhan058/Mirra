using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Mirra;

public partial class MainWindow
{
    const int CastPort = 38572;
    CancellationTokenSource? discovery;
    bool fillingAddress, manualAddress;
    string autoAddress = "";

    record Link(IPAddress Local, uint Mask, IPAddress Target, bool Usb);
    record Found(IPAddress Address, bool Usb, bool Responded, bool Known = false);

    static uint IPv4(IPAddress ip) => BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());

    static IEnumerable<Link> LocalLinks()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces()) {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or
                    NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211)) continue;
            string type = adapter.Description;
            bool tether = type.Contains("UsbNcm",StringComparison.OrdinalIgnoreCase)
                || type.Contains("RNDIS",StringComparison.OrdinalIgnoreCase)
                || type.Contains("Remote NDIS",StringComparison.OrdinalIgnoreCase)
                || type.Contains("Android USB",StringComparison.OrdinalIgnoreCase);
            IPInterfaceProperties props;
            try { props = adapter.GetIPProperties(); }
            catch (NetworkInformationException) { continue; }
            foreach (var address in props.UnicastAddresses) {
                var ip = address.Address;
                if (!PrivateAddress(ip) || address.PrefixLength is < 8 or > 30) continue;
                uint mask = IPv4(address.IPv4Mask);
                var gateway = props.GatewayAddresses.Select(g => g.Address)
                    .FirstOrDefault(g => PrivateAddress(g) && (IPv4(g) & mask) == (IPv4(ip) & mask));
                if (tether && gateway != null) {
                    yield return new(ip,mask,gateway,true);
                } else {
                    var broadcast = new byte[4];
                    BinaryPrimitives.WriteUInt32BigEndian(broadcast, IPv4(ip) | ~mask);
                    yield return new(ip,mask,new IPAddress(broadcast),false);
                }
            }
        }
    }

    static bool AcceptReply(Link link, UdpReceiveResult response, byte[] reply)
    {
        var from = response.RemoteEndPoint.Address;
        return response.RemoteEndPoint.Port == CastPort && PrivateAddress(from) && !from.Equals(link.Local)
            && (IPv4(from) & link.Mask) == (IPv4(link.Local) & link.Mask)
            && (!link.Usb || from.Equals(link.Target))
            && (response.Buffer.Length == reply.Length || response.Buffer.Length == reply.Length + 32)
            && response.Buffer.AsSpan(0,reply.Length).SequenceEqual(reply);
    }

    // Only a reply authenticated with the saved pairing can trigger automatic connection.
    static async Task<List<Found>> FindPhones(Link link, CancellationToken token, TrustedPhone? saved = null, IPAddress? direct = null)
    {
        var result = new List<Found>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(950);
        try {
            using var socket = new UdpClient(new IPEndPoint(link.Local,0)) { EnableBroadcast = !link.Usb };
            string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            byte[] query = Encoding.ASCII.GetBytes("MIRRA/1 FIND " + nonce);
            byte[] reply = Encoding.ASCII.GetBytes("MIRRA/1 HERE " + nonce);
            // Some Wi-Fi networks discard broadcasts but allow direct replies.
            // Only query the address the user entered, on its own local subnet.
            if (direct != null && !link.Usb && PrivateAddress(direct) &&
                !direct.Equals(link.Local) && !direct.Equals(link.Target) &&
                (IPv4(direct) & link.Mask) == (IPv4(link.Local) & link.Mask))
                await socket.SendAsync(query,new IPEndPoint(direct,CastPort),deadline.Token);
            await socket.SendAsync(query,new IPEndPoint(link.Target,CastPort),deadline.Token);
            while (result.Count < 8) {
                var response = await socket.ReceiveAsync(deadline.Token);
                var from = response.RemoteEndPoint.Address;
                if (!AcceptReply(link,response,reply)) continue;
                result.Add(new(from,link.Usb,true,saved?.Recognizes(reply,response.Buffer) == true));
                if (link.Usb) break;
            }
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or NetworkInformationException) {}
        return result;
    }

    static Found[] RankPhones(IEnumerable<Found> answers) => answers
        .OrderByDescending(p => p.Known).ThenByDescending(p => p.Responded).ThenByDescending(p => p.Usb)
        .ThenBy(p => IPv4(p.Address)).DistinctBy(p => p.Address).Take(8).ToArray();

    void StopDiscovery()
    {
        discovery?.Cancel();
        discovery = null;
    }

    async void StartDiscovery(bool preserveAddress = false)
    {
        StopDiscovery();
        if (!preserveAddress || !manualAddress) {
            manualAddress = false;
            FillAddress("");
        }
        Nearby.Children.Clear();
        DiscoveryLabel.Text = "Đang tìm điện thoại cùng mạng…";
        var saved = preview ? null : TrustedPhone.Load();
        if (saved != null && CastCode.Text.Length == 0) CastCode.Text = saved.Code;
        CodeLabel.Text = saved != null ? "Mã máy · đã ghép" : "Mã máy · 16 ký tự";
        PinLabel.Text = saved != null ? "PIN · có thể bỏ trống" : "PIN · 8 chữ số";
        ForgetViewer.Visibility = saved == null ? Visibility.Collapsed : Visibility.Visible;
        PairingHint.Text = saved == null ? "Chỉ nhập mã lần đầu nếu bạn bật Ghi nhớ máy tính này trên điện thoại trước khi chia sẻ." :
            "Đã ghép. Nếu không tự kết nối, nhập IP của điện thoại rồi bấm Kết nối. Có thể để trống PIN.";
        if (preview) return;
        using var scan = new CancellationTokenSource();
        discovery = scan;
        try {
            Found[] previous = [];
            for (int pass=0; pass<45; pass++) {
                scan.Token.ThrowIfCancellationRequested();
                var links = await Task.Run(() => LocalLinks().Distinct().ToArray(),scan.Token);
                if (discovery != scan) return;
                var usb = links.Where(l => l.Usb).Select(l => new Found(l.Target,true,false)).ToArray();
                if (pass == 0 && usb.Length > 0) ShowFound(RankPhones(usb));
                IPAddress? direct = null;
                if (manualAddress && CastAddress.Text.Count(c => c == '.') == 3)
                    IPAddress.TryParse(CastAddress.Text.Trim(),out direct);
                var replies = await Task.WhenAll(links.Select(l => FindPhones(l,scan.Token,saved,direct)));
                if (discovery != scan) return;
                var list = RankPhones(replies.SelectMany(a => a).Concat(usb));
                if (saved != null && list.FirstOrDefault() is { Known:true } known && !manualAddress
                    && CastPin.Password.Length == 0 && saved.MatchesCode(CastCode.Text) && CastPage.IsVisible) {
                    FillAddress(known.Address.ToString());
                    await RunCast(known.Address,"","",saved);
                    return;
                }
                if (pass == 0 || !previous.SequenceEqual(list) || direct != null) ShowFound(list);
                previous = list;
                await Task.Delay(1850,scan.Token);
            }
            if (discovery == scan) DiscoveryLabel.Text = "Đã dừng tìm · Nhấn Tìm lại để tiếp tục";
        }
        catch (OperationCanceledException) {}
        catch (Exception ex) when (ex is NetworkInformationException or SocketException) {
            if (discovery == scan) DiscoveryLabel.Text = "Không đọc được mạng · Nhập IP bên dưới";
        }
        finally { if (discovery == scan) discovery = null; }
    }

    void FillAddress(string address)
    {
        fillingAddress = true;
        CastAddress.Text = autoAddress = address;
        fillingAddress = false;
    }

    void ShowFound(Found[] list)
    {
        Nearby.Children.Clear();
        var best = list.FirstOrDefault();
        DiscoveryLabel.Text = best == null ? "Chưa có phản hồi · Vẫn có thể nhập IP"
            : list.Length > 1 ? "Chọn điện thoại theo địa chỉ IP"
            : best.Responded ? (best.Usb ? "Đã tìm thấy Mirra qua USB" : "Đã tìm thấy Mirra cùng mạng")
            : manualAddress ? "Đã nhận mạng USB · Dùng IP bạn nhập" : "Đã điền IP từ mạng USB · Chờ Mirra";
        if (!manualAddress && !CastAddress.IsKeyboardFocused) {
            string chosen = best?.Address.ToString() ?? "";
            if (autoAddress != chosen && (autoAddress.Length == 0 || (CastCode.Text.Length == 0 && CastPin.Password.Length == 0)))
                FillAddress(chosen);
        }
        if (manualAddress && list.Any(item => item.Responded && item.Address.ToString() == CastAddress.Text.Trim()))
            DiscoveryLabel.Text = "Mirra đã phản hồi tại IP bạn nhập";
        if (list.Length == 0 || (list.Length == 1 && (!manualAddress || list[0].Address.ToString() == CastAddress.Text.Trim()))) return;
        foreach (var item in list) {
            string address = item.Address.ToString();
            var button = new Button { Content = (item.Usb ? "USB  " : "LAN  ")+address, Height=32,
                FontSize=13, Margin=new Thickness(0,4,6,0), Padding=new Thickness(9,0,9,0) };
            button.SetResourceReference(BackgroundProperty,"EditBackground");
            button.Click += (_,_) => { manualAddress = true; FillAddress(address); CastCode.Focus(); };
            Nearby.Children.Add(button);
        }
    }

    void AddressEdited(object sender,TextChangedEventArgs e)
    {
        if (!fillingAddress) manualAddress = true;
    }

    void RefreshDiscovery(object sender,RoutedEventArgs e)
    {
        if (castSession == null) StartDiscovery(preserveAddress:true);
    }
}
