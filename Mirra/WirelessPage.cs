using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using QRCoder;

namespace Mirra;

public partial class MainWindow
{
    CancellationTokenSource? wifiTask;
    string? lastPairingAddress;

    void StopWireless()
    {
        var task = wifiTask;
        wifiTask = null;
        task?.Cancel();
        WifiQr.Source = null;
        WifiPin.Clear();
        WifiInputs.IsEnabled = WifiTabs.IsEnabled = WifiConnect.IsEnabled = true;
    }

    async void OpenWireless(object sender, RoutedEventArgs e)
    {
        if (session != null || installing || quitting) return;
        lastPairingAddress = null;
        Page(WirelessPage,"Kết nối Wi-Fi");
        ShowWifiMode(devices.Any(d => d.Wireless && d.Ready) ? WifiKnownTab : WifiCodeTab);
        if (preview || WifiKnownTab.IsChecked == true) return;
        // Opening via --wifi runs before the normal device scan. Do not
        // interrupt a pairing method the user has already started.
        try {
            var latest = await Engine.Scan();
            if (quitting || WirelessPage.Visibility != Visibility.Visible || wifiTask != null ||
                WifiCodeTab.IsChecked != true || WifiAddress.Text.Length != 0 || WifiPin.Password.Length != 0) return;
            SetDevices(latest);
            Render();
            if (latest.Any(d => d.Wireless && d.Ready)) ShowWifiMode(WifiKnownTab);
        } catch (Exception) {
            if (WirelessPage.IsVisible && wifiTask == null) WifiStatus.Text = "Chưa đọc được danh sách ADB. Kiểm tra adb.exe rồi mở lại.";
        }
    }

    void WifiMode(object sender, RoutedEventArgs e) => ShowWifiMode((RadioButton)sender);
    void RenewWifiQr(object sender, RoutedEventArgs e) => ShowWifiMode(WifiQrTab);

    void ShowWifiMode(RadioButton tab, string? notice = null)
    {
        StopWireless();
        tab.IsChecked = true;
        bool qr = tab == WifiQrTab, paired = tab == WifiKnownTab;
        WifiQrPanel.Visibility = qr ? Visibility.Visible : Visibility.Collapsed;
        WifiForm.Visibility = WifiConnect.Visibility = qr ? Visibility.Collapsed : Visibility.Visible;
        WifiPinPanel.Visibility = paired ? Visibility.Collapsed : Visibility.Visible;
        WifiFields.Visibility = Visibility.Visible;
        WifiDevices.Visibility = Visibility.Collapsed;
        OtherWifi.Visibility = Visibility.Collapsed;
        WifiDevices.ItemsSource = null;
        WifiAddress.Clear();
        WifiAddress.IsReadOnly = false;
        WifiAddressLabel.Text = paired ? "Địa chỉ IP và cổng kết nối" : "Địa chỉ IP và cổng ghép nối";
        WifiInstruction.Text = paired
            ? "Nhập địa chỉ IP và cổng ở màn hình chính Gỡ lỗi qua Wi-Fi. Cổng này khác cổng trong hộp ghép nối."
            : "Chọn Ghép nối thiết bị bằng mã ghép nối. Giữ hộp thoại mở và nhập hai thông tin bên dưới.";
        WifiConnect.Content = paired ? "Kết nối và chiếu" : "Ghép nối và chiếu";
        WifiStatus.Text = notice ?? (paired ? "Ví dụ  192.168.1.20:41001" :
            "Nhập cả IP và cổng, ví dụ 192.168.1.20:37001. Chỉ ghép với máy tính bạn tin cậy.");
        Motion.Enter(WifiInputs,y:5,ms:150);
        if (qr) { StartWifiQr(); return; }
        if (paired && notice == null) {
            var ready = devices.Where(d => d.Wireless && d.Ready).ToArray();
            if (ready.Length != 0) {
                WifiDevices.ItemsSource = ready;
                WifiDevices.Visibility = Visibility.Visible;
                OtherWifi.Visibility = Visibility.Visible;
                WifiDevices.SelectedIndex = 0;
                WifiInstruction.Text = "Chọn điện thoại đã kết nối qua Wi-Fi để xem và điều khiển.";
                WifiStatus.Text = "Không cần cáp USB hoặc APK. Nhấn F10 khi đang chiếu để chỉnh bố cục bàn phím.";
                WifiConnect.Content = "Bắt đầu chiếu qua Wi-Fi";
                WifiFields.Visibility = Visibility.Collapsed;
                return;
            }
        }
        WifiAddress.Focus();
    }

    void ChooseWireless(object sender, SelectionChangedEventArgs e)
    {
        if (WifiDevices.SelectedItem is Device d) WifiDevices.ToolTip = d.Model + "  ·  Wi-Fi";
    }

    void ManualWifi(object sender, RoutedEventArgs e) =>
        ShowWifiMode(WifiKnownTab,"Dùng địa chỉ đang hiển thị trên điện thoại đã ghép.");

    void WifiEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.IsRepeat || wifiTask != null) return;
        e.Handled = true;
        if (sender == WifiAddress && WifiCodeTab.IsChecked == true) WifiPin.Focus();
        else ConnectWireless(sender,e);
    }

    void ConnectWireless(object sender, RoutedEventArgs e)
    {
        if (wifiTask != null || preview) return;
        if (WifiKnownTab.IsChecked == true && WifiDevices.SelectedItem is Device selected) {
            BeginWireless(selected);
            return;
        }
        string target = WifiAddress.Text.Trim();
        if (!WirelessAdb.Endpoint(target,out _)) {
            WifiStatus.Text = "Cần IP nội bộ và cổng, ví dụ 192.168.1.20:37001.";
            WifiAddress.Focus();
            return;
        }
        string? code = WifiCodeTab.IsChecked == true ? WifiPin.Password.Trim() : null;
        if (code != null && (code.Length != 6 || !code.All(char.IsAsciiDigit))) {
            WifiStatus.Text = "Nhập mã 6 chữ số trong hộp Ghép nối với thiết bị trên điện thoại.";
            WifiPin.Focus();
            return;
        }
        if (code == null && target == lastPairingAddress) {
            WifiStatus.Text = "Đây là cổng ghép nối vừa dùng. Đóng hộp mã rồi lấy IP và cổng ở màn hình chính Gỡ lỗi qua Wi-Fi.";
            return;
        }
        WifiPin.Clear();
        StartWireless(target,code,null);
    }

    static BitmapImage WifiImage(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text,QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        using var stream = new MemoryStream(png.GetGraphic(8));
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    void StartWifiQr()
    {
        var qr = new WirelessAdb.PairQr();
        WifiQr.Source = WifiImage(qr.Payload);
        WifiStatus.Text = "Đang chờ quét trong 2 phút. Chỉ quét bằng mục Gỡ lỗi qua Wi-Fi.";
        if (!preview) StartWireless("",qr.Password,qr.Name);
    }

    async void StartWireless(string address, string? secret, string? qrName)
    {
        using var task = new CancellationTokenSource();
        wifiTask = task;
        var token = task.Token;
        bool paired = false, waiting = qrName != null;
        try {
            if (qrName != null) {
                var started = Environment.TickCount64;
                while (Environment.TickCount64 - started < 120000) {
                    string output = await WirelessAdb.ListServices(token);
                    token.ThrowIfCancellationRequested();
                    var target = WirelessAdb.QrTarget(WirelessAdb.Services(output),qrName);
                    if (target != null) { address = target; break; }
                    await Task.Delay(1000,token);
                }
                if (address.Length == 0) {
                    WifiStatus.Text = "Đã hết thời gian chờ. Tạo mã mới hoặc dùng Mã 6 số nếu Wi-Fi chặn tìm thiết bị.";
                    return;
                }
                waiting = false;
                WifiQr.Source = null;
                WifiQrPanel.Visibility = Visibility.Collapsed;
            }
            WifiTabs.IsEnabled = WifiInputs.IsEnabled = WifiConnect.IsEnabled = false;
            WifiStatus.Text = secret == null ? "Đang kết nối qua Wi-Fi…" : "Đang ghép nối với điện thoại…";
            Device? device;
            if (secret != null) {
                var guid = await WirelessAdb.Pair(address,secret,token);
                token.ThrowIfCancellationRequested();
                lastPairingAddress = address;
                paired = true;
                WifiStatus.Text = "Đã ghép nối. Đang tìm cổng chiếu của điện thoại…";
                device = await WirelessAdb.AfterPair(address,guid,token);
            } else device = await WirelessAdb.Connect(address,token);
            token.ThrowIfCancellationRequested();
            if (device == null) throw new IOException();
            BeginWireless(device);
        } catch (Exception) when (token.IsCancellationRequested) {
            // The dialog was closed or another pairing method was selected.
        } catch (Exception) {
            if (paired) ShowWifiMode(WifiKnownTab,"Đã ghép thành công. Chưa tìm thấy cổng chiếu tự động. Nhập IP và cổng kết nối phía trên để tiếp tục.");
            else if (waiting) WifiStatus.Text = "Không tìm được thiết bị bằng QR. Chuyển sang Mã 6 số để nhập trực tiếp.";
            else if (qrName != null) ShowWifiMode(WifiCodeTab,"Chưa ghép được bằng QR. Thử mã 6 số hoặc tạo mã QR mới.");
            else WifiStatus.Text = secret == null
                ? "Chưa kết nối được. Kiểm tra cùng Wi-Fi, đúng cổng kết nối và máy tính đã được ghép."
                : "Chưa ghép được. Mở lại hộp ghép nối và nhập cổng cùng mã 6 số mới.";
        } finally {
            if (wifiTask == task) StopWireless();
        }
    }

    void BeginWireless(Device device)
    {
        if (quitting || session != null || !device.Ready || !device.Wireless) return;
        phone = device;
        // Don't immediately switch to the plugged-in device when this session ends.
        if (devices.Any(d => d.Usb && d.Serial == prefs.AutoSerial)) autoOpen.Mark(prefs.AutoSerial);
        SetDevices(devices.Where(d => d.Serial != device.Serial).Append(device).ToList());
        ClosePage(this,new());
        Render();
        _ = Mirror(device);
    }
}
