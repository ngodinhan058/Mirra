using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Mirra;

public record Device(string Serial, string State, string Model, bool Usb)
{
    public bool Ready => State == "device";
    public bool Wireless => WirelessAdb.IsTransport(Serial);
    public override string ToString() => Wireless ? Model + "  ·  Wi-Fi" +
        (WirelessAdb.Endpoint(Serial, out _) ? "  ·  " + Serial : "") : Model + "  ·  " + Serial;
    public static List<Device> Parse(string output)
    {
        List<Device> devices = new();
        foreach (var line in output.Split('\n'))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || fields[1] is not ("device" or "unauthorized" or "offline" or "authorizing" or "recovery" or "sideload" or "bootloader")) continue;
            string serial = fields[0];
            bool wireless = WirelessAdb.IsTransport(serial);
            if (serial.StartsWith("emulator-") || serial.Contains("_adb._tcp") ||
                (!wireless && (serial.Contains(':') || serial.Contains("_adb-tls-"))) ||
                (wireless && fields[1] != "device")) continue;
            var name = fields.FirstOrDefault(x => x.StartsWith("model:"))?[6..].Replace('_', ' ');
            devices.Add(new(serial, fields[1], name ?? "Android", !wireless && fields.Any(x => x.StartsWith("usb:"))));
        }
        return devices.OrderBy(d => d.Wireless).ToList();
    }
}

public class Preferences
{
    public string? AutoSerial { get; set; }
    public string? AutoModel { get; set; }
    // Old Tray meant hide on close. Never apply it to the minimize button.
    public bool MinimizeToTray { get; set; }
    public int Quality { get; set; } = 1;
    public bool Audio { get; set; } = true;
    public bool DarkScreen { get; set; }
    public bool DarkTheme { get; set; }
    public bool Awake { get; set; }
    public bool MappingNotice { get; set; } = true;
    public bool Top { get; set; }

    private static string FileName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mirra", "settings.json");
    public static Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) ?? new(); }
        catch (Exception e) when(e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this));
        File.Move(FileName + ".tmp", FileName, true);
    }
    public IEnumerable<string> Arguments(Device phone)
    {
        yield return "--serial=" + phone.Serial;
        yield return "--window-title=Mirra  ·  " + phone.Model;
        if (Quality != 2) yield return "--max-size=" + (Quality == 0 ? 1024 : 1920);
        yield return "--max-fps=" + (Quality == 0 ? 30 : Quality == 1 ? 60 : 120);
        yield return "--video-bit-rate=" + (Quality == 0 ? "4M" : Quality == 1 ? "10M" : "24M");
        if (!Audio) yield return "--no-audio";
        if (DarkScreen) yield return "--turn-screen-off";
        if (Awake) yield return "--stay-awake";
    }
}

// A manual close suppresses relaunch until the next USB connection.
public sealed class AutoOpen
{
    string? handled;
    public void Mark(string? serial) => handled = serial;
    public Device? Next(IReadOnlyList<Device> list, string? saved, bool busy)
    {
        var phone = list.FirstOrDefault(d => d.Serial == saved);
        if (phone is null || !phone.Ready) handled = null;
        if (busy || phone is not { Ready: true, Usb: true } || handled == saved) return null;
        handled = saved;
        return phone;
    }
}

public static class Engine
{
    public static string Root => AppContext.BaseDirectory;
    public static string Binary(string name) => Path.Combine(Root, name);
    public static Process Launch(string name, IEnumerable<string> args, nint videoHost = 0, bool appProfiles = false, bool input = false)
    {
        var start = new ProcessStartInfo(Binary(name)) {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Root,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment["ADB"] = Binary("adb.exe");
        if (input) start.StandardInputEncoding = new UTF8Encoding(false);
        start.Environment["SCRCPY_SERVER_PATH"] = Binary("scrcpy-server");
        start.Environment.Remove("ANDROID_SERIAL");
        start.Environment.Remove("MIRRA_VIDEO_HOST");
        start.Environment.Remove("MIRRA_APP_PROFILES");
        if (appProfiles) start.Environment["MIRRA_APP_PROFILES"] = "1";
        if (videoHost != 0)
        {
            start.Environment["MIRRA_VIDEO_HOST"] = videoHost.ToString();
            start.Environment["MIRRA_CONFIRM_EDIT"] = "1";
            start.Environment["MIRRA_WIDGET_MOTION"] = System.Windows.SystemParameters.ClientAreaAnimation ? "1" : "0";
            start.ArgumentList.Add("--window-borderless");
            start.ArgumentList.Add("--background-color=#11182C");
        }
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException("Không thể mở " + name);
    }
    public static async Task<string> Adb(int seconds, params string[] args)
    {
        using var p = Launch("adb.exe", args);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = p.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await p.WaitForExitAsync(timeout.Token);
            string result = (await stdout).Trim(), err = (await stderr).Trim();
            if (p.ExitCode != 0 || result.Contains("Failure [")) throw new IOException(string.IsNullOrEmpty(err) ? result : err);
            return result;
        }
        catch (OperationCanceledException)
        {
            if (!p.HasExited) p.Kill();
            throw new TimeoutException("ADB không phản hồi. Hãy kiểm tra lại cáp USB.");
        }
    }
    public static async Task<List<Device>> Scan()
    {
        var list = Device.Parse(await Adb(8, "devices", "-l"));
        // Windows platform-tools may omit the usb: path. Ask adb for the single physical USB target.
        if (list.Any(d => d.Ready && !d.Usb && !d.Wireless))
        {
            try
            {
                string usb = await Adb(4, "-d", "get-serialno");
                int i = list.FindIndex(d => !d.Wireless && d.Serial == usb);
                if (i >= 0) list[i] = list[i] with { Usb = true };
            }
            catch (IOException) { /* Ambiguous USB target. Require manual selection. */ }
        }
        return list;
    }
}
