using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace Mirra;

public partial class MainWindow
{
    CancellationTokenSource? appWatch;
    int noticeVersion;
    string? lastNotice;
    const string FocusScript = "while true; do dumpsys window displays | grep -E 'mCurrentFocus=|mFocusedApp=|isKeyguardShowing=|mShowingLockscreen='; echo MIRRA_END || exit; sleep 0.32; done";

    void StopAppWatch()
    {
        appWatch?.Cancel();
        appWatch?.Dispose();
        appWatch = null;
        lastNotice = null;
        ++noticeVersion;
        AppStatus.Visibility = Visibility.Collapsed;
    }

    async Task WatchApplication(string serial, CancellationToken token)
    {
        // Use one local USB shell per session, with no network service or APK.
        var focus = new ForegroundApp();
        try {
            string home = await Engine.Adb(3, "-s", serial, "shell", "cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.HOME");
            focus.Home = home.Split('\n').Last().Split('/')[0].Trim();
        } catch (Exception) { /* Known launchers are also recognized locally. */ }
        while (!token.IsCancellationRequested && !quitting && !stopping) {
            try {
                using var process = Engine.Launch("adb.exe", ["-s", serial, "shell", FocusScript]);
                try {
                    _ = process.StandardError.ReadToEndAsync();
                    var dump = new StringBuilder();
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    deadline.CancelAfter(2200);
                    while (!token.IsCancellationRequested && !stopping && !quitting) {
                        string? line = await process.StandardOutput.ReadLineAsync(deadline.Token);
                        if (line == null || dump.Length > 16384) break;
                        if (line != "MIRRA_END") { dump.AppendLine(line); continue; }
                        if (token.IsCancellationRequested || stopping || quitting) return;
                        AlignApplication(focus.Sample(dump.ToString()));
                        dump.Clear();
                        deadline.CancelAfter(1800);
                    }
                } finally {
                    if (!process.HasExited) process.Kill();
                }
            } catch (Exception) when (!token.IsCancellationRequested) {
                // Loss of focus information must never keep touches pressed.
            } catch (Exception) { return; }
            if (token.IsCancellationRequested || stopping || quitting) return;
            AlignApplication(focus.Sample(""));
            await Task.Delay(700);
        }
    }

    void AlignApplication(string? package)
    {
        // Use the renderer acknowledgement, not a cached send. Retry if a
        // switch crossed F10 or the native child was still connecting.
        if (string.IsNullOrEmpty(package) || (Game.Editing && Game.Package != package)) {
            bool home = package == "" && !Game.Editing;
            if (!Game.Suspended || (home && Game.Package.Length != 0))
                Video.SendGameCommand(GameCommand.SuspendApp, home ? 1 : 0);
            return;
        }
        if (Game.Package != package) {
            Video.SendGameCommand(GameCommand.AppStart, package.Length);
            foreach (char c in package) Video.SendGameCommand(GameCommand.AppByte, c);
            // Enable only if the renderer finds a saved layout for this app.
            Video.SendGameCommand(GameCommand.ApplyApp, 1);
        } else if (Game.Suspended && !Game.LoadError) {
            // A transient overlay must not undo a manual F9 toggle.
            Video.SendGameCommand(GameCommand.ResumeApp, 0);
        }
    }

    void SyncApplicationRail()
    {
        bool available = !Game.Suspended && Game.Package.Length != 0;
        RailEdit.IsEnabled = available || Game.Editing;
        string app = AppLayouts.Label(Game.Package);
        string edit = "Chỉnh bố cục phím" + (Game.Shortcut(10) == "" ? "" : "  ·  F10");
        string state = Game.Mapping ? "Bàn phím đang bật" : "Bàn phím đang tắt";
        if (!Game.Editing) RailEdit.ToolTip = Game.LoadError ? "Không đọc được bố cục. Kiểm tra thư mục Keymaps."
            : !available ? "Đang tạm dừng · Mở một ứng dụng trên điện thoại"
            : !Game.HasSaved ? $"{edit}\n{app}  ·  Chưa có bố cục"
            : $"{edit}\n{app}  ·  {Game.LayoutName}\n{state}" +
                (Game.Shortcut(9) == "" ? "" : "  ·  F9 để " + (Game.Mapping ? "tắt" : "bật"));
        AutomationProperties.SetHelpText(RailEdit, app);
        if (available && Game.HasSaved && !Game.Mapping && !Game.Editing) RailEdit.Tag = "Paused";
        else if (RailEdit.Tag as string == "Paused") RailEdit.Tag = null;

        if (Game.Editing || !available || !Game.HasSaved) {
            if (!available || Game.Editing) {
                ++noticeVersion;
                AppStatus.Visibility = Visibility.Collapsed;
            }
            if (Game.Package.Length == 0 || !Game.HasSaved) lastNotice = null;
            return;
        }
        string status = app + "   ·   " + Game.LayoutName + "   ·   " + state;
        if (status != lastNotice && prefs.MappingNotice) ShowAppNotice(status);
        lastNotice = status;
    }

    async void ShowAppNotice(string text)
    {
        int version = ++noticeVersion;
        AppStatus.Text = text;
        AppStatus.Visibility = Visibility.Visible;
        await Task.Delay(1800);
        if (version == noticeVersion) AppStatus.Visibility = Visibility.Collapsed;
    }
}
