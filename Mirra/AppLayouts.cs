using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mirra;

internal record SavedApp(string Package, string[] Names)
{
    public override string ToString() => AppLayouts.Label(Package);
}

internal static class AppLayouts
{
    internal const string Zzz = "com.HoYoverse.NapVn", Hsr = "com.HoYoverse.hkrpgvn";
    internal static string Folder => Engine.Binary("Keymaps");
    internal static bool Valid(string package) => package.Length <= 180 &&
        Regex.IsMatch(package, @"\A[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+\z");
    internal static string Label(string package) => package switch {
        Zzz or "com.HoYoverse.Nap" => "Zenless Zone Zero",
        Hsr or "com.HoYoverse.hkrpgoversea" => "Honkai: Star Rail",
        "" => "",
        _ => ShortName(package)
    };

    static string ShortName(string package)
    {
        string word = package[(package.LastIndexOf('.') + 1)..].Replace('_', ' ').Trim();
        if (word.Length == 0) return "Ứng dụng";
        return char.ToUpperInvariant(word[0]) + word[1..];
    }

    // A legacy file has no application IDs. Only migrate the two verified VN
    // profiles. Leave the original file untouched, even on subsequent starts.
    internal static void Prepare(string root)
    {
        string dir = Path.Combine(root, "Keymaps");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(root, "scrcpy_keymap.ini");
        if (!File.Exists(path)) return;
        string[] lines = File.ReadAllLines(path);
        foreach (var (name, package) in new[] { ("ZZZ", Zzz), ("hsr", Hsr) }) {
            string target = Path.Combine(dir, $"p.{package}.ini");
            if (File.Exists(target)) continue;
            int index = Array.FindIndex(lines, l => l.Equals($"[profile:{name}]", StringComparison.OrdinalIgnoreCase));
            if (index < 0) continue;
            var body = lines.Skip(index+1).TakeWhile(l => !l.StartsWith('[') && !l.StartsWith("id=")).ToArray();
            if (!body.Any(l => l.StartsWith("joystick="))) continue;
            string id = Guid.NewGuid().ToString("N"), temp = target + "." + id + ".tmp";
            string[] header = ["# scrcpy keymap configuration", "active_profile=" + lines[index][9..^1],
                "active_id=" + id, "", lines[index], "id=" + id];
            File.WriteAllLines(temp, header.Concat(body));
            File.Move(temp, target);
        }
    }

    internal static List<SavedApp> Read(string folder)
    {
        var result = new List<SavedApp>();
        if (!Directory.Exists(folder)) return result;
        foreach (string path in Directory.EnumerateFiles(folder, "p.*.ini")) {
            string package = Path.GetFileNameWithoutExtension(path)[2..];
            if (!Valid(package)) continue;
            string[] lines = File.ReadAllLines(path);
            var names = lines.Where(l => l.StartsWith("[profile:") && l.EndsWith(']') && l.Length > 10)
                .Select(l => l[9..^1]).Take(12).ToArray();
            if (names.Length != 0)
                result.Add(new(package, names));
        }
        return result.OrderBy(a => a.ToString()).ToList();
    }
}

// null means an overlay, lockscreen or unknown focus. Empty means Home.
// A new package must be present in two consecutive samples before enabling input.
internal sealed class ForegroundApp
{
    internal string Home { get; set; } = "";
    string? previous;
    internal string? Sample(string dump)
    {
        string? found = Parse(dump);
        bool stable = found != null && found == previous;
        previous = found;
        return stable ? found : null;
    }
    string? Parse(string dump)
    {
        if (Regex.IsMatch(dump, @"(isKeyguardShowing|mShowingLockscreen|mKeyguardShowing)=true")) return null;
        string window = Regex.Match(dump, @"mCurrentFocus=Window\{[^\r\n}]*?\bu\d+ ([A-Za-z0-9_.]+)/").Groups[1].Value;
        string activity = Regex.Match(dump, @"mFocusedApp=[^\r\n}]*?\bu\d+ ([A-Za-z0-9_.]+)/").Groups[1].Value;
        if (!AppLayouts.Valid(window) || window != activity ||
            window is "com.android.systemui" or "com.android.permissioncontroller" or
                "com.google.android.permissioncontroller" or "com.android.intentresolver") return null;
        if (window == Home || window is "com.google.android.apps.nexuslauncher" or "com.android.launcher3" or "com.android.launcher") return "";
        return window;
    }
}
