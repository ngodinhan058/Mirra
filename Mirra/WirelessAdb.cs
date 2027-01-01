using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Mirra;

internal static class WirelessAdb
{
    internal const string ConnectType = "_adb-tls-connect._tcp";
    internal const string PairType = "_adb-tls-pairing._tcp";
    internal record Service(string Name, string Type, string Address);
    internal sealed class PairQr
    {
        internal readonly string Name = "studio-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(10));
        internal readonly string Password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        internal string Payload => $"WIFI:T:ADB;S:{Name};P:{Password};;";
    }

    internal static bool Endpoint(string value, out string address)
    {
        address = "";
        if (!Regex.IsMatch(value, @"\A(?:[0-9]{1,3}\.){3}[0-9]{1,3}:[0-9]{1,5}\z") ||
            !IPEndPoint.TryParse(value,out var endpoint) || endpoint.Port == 0 ||
            endpoint.ToString() != value) return false;
        var b = endpoint.Address.GetAddressBytes();
        if (!(b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168)) return false;
        address = endpoint.Address.ToString();
        return true;
    }

    internal static bool IsTransport(string serial) => Endpoint(serial,out _) ||
        Regex.IsMatch(serial,@"\Aadb-[A-Za-z0-9_-]+\._adb-tls-connect\._tcp\.?\z");

    internal static IEnumerable<Service> Services(string output)
    {
        foreach (string line in output.Split('\n')) {
            string[] fields = line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3 || !Endpoint(fields[2],out _)) continue;
            string kind = fields[1].TrimEnd('.');
            if (kind is ConnectType or PairType)
                yield return new(fields[0],kind,fields[2]);
        }
    }

    internal static string? QrTarget(IEnumerable<Service> services, string name) =>
        services.FirstOrDefault(s => s.Type == PairType && s.Name == name)?.Address;

    internal static Task<string> ListServices(CancellationToken token) =>
        Run(["mdns","services"],null,5,token);

    internal static async Task<Device[]> Devices(CancellationToken token) =>
        Device.Parse(await Run(["devices","-l"],null,6,token)).Where(d => d.Wireless && d.Ready).ToArray();

    // Keep PINs and QR passwords out of process arguments, logs and preferences.
    static async Task<string> Run(string[] args, string? input, int seconds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var p = Engine.Launch("adb.exe",args,input:input != null);
        var stdout = p.StandardOutput.ReadToEndAsync(deadline.Token);
        var stderr = p.StandardError.ReadToEndAsync(deadline.Token);
        try {
            if (input != null) {
                p.StandardInput.NewLine = "\n";
                await p.StandardInput.WriteLineAsync(input.AsMemory(),deadline.Token);
                p.StandardInput.Close();
            }
            await p.WaitForExitAsync(deadline.Token);
            string output = (await stdout) + "\n" + (await stderr);
            token.ThrowIfCancellationRequested();
            if (p.ExitCode != 0) throw new IOException("ADB");
            return output;
        } finally {
            if (!p.HasExited) {
                try { p.Kill(); } catch (InvalidOperationException) {}
            }
        }
    }

    internal static async Task<string?> Pair(string target, string secret, CancellationToken token)
    {
        if (!Endpoint(target,out _)) throw new ArgumentException(nameof(target));
        string result = await Run(["pair",target],secret,25,token);
        if (!result.Contains("Successfully paired",StringComparison.OrdinalIgnoreCase)) throw new IOException("Pair");
        var guid = Regex.Match(result,@"\[guid=(adb-[A-Za-z0-9_-]+)\]");
        return guid.Success ? guid.Groups[1].Value : null;
    }

    internal static async Task<Device?> Connect(string target, CancellationToken token)
    {
        if (!Endpoint(target,out _)) throw new ArgumentException(nameof(target));
        var output = await Run(["connect",target],null,12,token);
        if (!output.Split('\n').Any(l => l.Trim().StartsWith("connected to ",StringComparison.OrdinalIgnoreCase)
            || l.Trim().StartsWith("already connected to ",StringComparison.OrdinalIgnoreCase))) return null;
        for (int i=0; i<6; i++) {
            var device = (await Devices(token)).FirstOrDefault(d => d.Serial == target);
            if (device != null) return device;
            await Task.Delay(400,token);
        }
        return null;
    }

    internal static string? ConnectTarget(IEnumerable<Service> services, string pairing, string? guid)
    {
        if (!Endpoint(pairing,out string ip)) return null;
        var choices = services.Where(s => s.Type == ConnectType && s.Address != pairing &&
            Endpoint(s.Address,out string host) && host == ip && (guid == null || s.Name == guid))
            .Select(s => s.Address).Distinct().Take(2).ToArray();
        return choices.Length == 1 ? choices[0] : null;
    }

    internal static async Task<Device?> AfterPair(string pairing, string? guid, CancellationToken token)
    {
        // The pairing port closes after enrollment. Only use the separate TLS
        // connection service for this exact device, never another nearby phone.
        for (int i=0; i<7; i++) {
            await Task.Delay(650,token);
            var ready = await Devices(token);
            if (guid != null && ready.FirstOrDefault(d => d.Serial.TrimEnd('.') == guid + "." + ConnectType) is Device device)
                return device;
            string? target = ConnectTarget(Services(await ListServices(token)),pairing,guid);
            if (target != null)
                return ready.FirstOrDefault(d => d.Serial == target) ?? await Connect(target,token);
        }
        return null;
    }
}
