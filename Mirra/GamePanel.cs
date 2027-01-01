using System;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;

namespace Mirra;

// Keep in sync with sc_keymap_command in app/src/keymap.c.
internal enum GameCommand
{
    Mapping = 1, Edit, Hints, Stretch, Select, Add, Joystick, Aim,
    Reset = 14, Delete, StartName, NameByte, SaveName,
    DoubleTap = 19, Repeat, LongPress, ToggleHold, ReleaseTap = 24,
    RequestDiscard = 29, ResolveDiscard,
    AppStart = 33, AppByte, ApplyApp, SuspendApp, ResumeApp, ImportLayout, SetKeyboard,
    MouseLeft = 40, MouseRight, Camera, Burst, Macro, Script,
    SequenceStart = 46, SequenceFrom, SequenceTo, SequenceStep, SequenceApply, SequenceCancel,
    Place = 64
}

public partial class GamePanel : UserControl
{
    string[] names = [];
    int current;
    internal string Package { get; private set; } = "";
    internal bool AppMode { get; private set; }
    internal bool Suspended => (stateFlags & (1 << 18)) != 0;
    internal bool HasSaved => (stateFlags & (1 << 19)) != 0;
    internal bool LoadError => (stateFlags & (1 << 20)) != 0;
    internal string LayoutName => names.ElementAtOrDefault(current) ?? "";
    bool discardPending;
    internal Func<bool>? ConfirmDiscard;
    internal event Action<SequenceRequest?>? SequenceChanged;
    internal bool Editing { get; private set; }
    internal bool Mapping => (stateFlags & 1) != 0;
    internal bool HasLeftMouse => (stateFlags & 64) != 0;
    internal bool HasRightMouse => (stateFlags & 128) != 0;
    internal bool Hints => (stateFlags & 4) != 0;
    internal bool Stretch => (stateFlags & 8) != 0;
    internal string Shortcut(int key) => (stateFlags & (2048 << (key - 7))) == 0 ? "F" + key : "";
    int stateFlags;
    internal bool WaitingForKey => Editing && !Suspended && (stateFlags & 512) != 0;
    internal Action<GameCommand,int>? Send;
    internal event Action? EnteredEditor;
    internal event Action? LeftEditor;
    internal event Action? ControlsUpdated;
    internal event Action? BindingChanged;
    internal event Action<bool>? FullscreenBindingChanged;
    public GamePanel()
    {
        InitializeComponent();

        Motion.OnShow(Editor, y: 9, ms: 170, delay: 40);
        IsVisibleChanged += (_,_) => {
            if (!IsVisible && !Editing) ResetEditor();
        };
        foreach (var button in GestureTools.Children.OfType<ButtonBase>()) {
            var command = Enum.Parse<GameCommand>((string)button.Tag);
            EnablePlacement(button,command);
            string title = command == GameCommand.Add ? "Điểm chạm" : AutomationProperties.GetName(button);
            string help = (string)button.ToolTip;
            AutomationProperties.SetHelpText(button, help);
            var guide = new GestureGuide(command, title, help);
            var tip = new ToolTip { Style = (Style)FindResource("GuidePopup"), Content = guide };
            button.ToolTip = tip;
            ToolTipService.SetPlacementTarget(button, GestureTools);
            button.ToolTipOpening += (_,e) => {
                if (WaitingForKey || button.IsMouseCaptured || !button.IsVisible) { e.Handled = true; return; }
                guide.AimKey = AimLabel;
                tip.VerticalOffset = button.TranslatePoint(new Point(0, button.ActualHeight / 2), GestureTools).Y - 139;
            };
            tip.Opened += (_,_) => { Motion.Enter(guide, y: 4, ms: 120); guide.Play(); };
            tip.Closed += (_,_) => guide.Stop();
            // WPF normally keeps the old popup while waiting for the next one.
            button.MouseLeave += (_,_) => { if (tip.IsOpen) tip.IsOpen = false; };
            button.PreviewMouseDown += (_,_) => { if (tip.IsOpen) tip.IsOpen = false; };
            button.IsEnabledChanged += (_,_) => { if (!button.IsEnabled) tip.IsOpen = false; };
            button.IsVisibleChanged += (_,_) => { if (!button.IsVisible) tip.IsOpen = false; };
        }
        Edit.ToolTip = "Mở trình chỉnh phím (F10)";

        ConfigureTips(this);
        ClearState();
    }

    internal string AimLabel { get; private set; } = "";
    internal Func<Point,int?>? VideoPosition;

    // A popup follows the pointer over the native SDL child, where WPF
    // adorners would be obscured. Capture keeps mouse-up in this process.
    void EnablePlacement(ButtonBase button, GameCommand tool)
    {
        var ghost = new Popup {
            PlacementTarget = button, Placement = PlacementMode.Relative,
            AllowsTransparency = true, IsHitTestVisible = false, StaysOpen = true,
            Child = new Border {
                Width = 82, Height = 60, CornerRadius = new CornerRadius(12),
                Background = new System.Windows.Media.VisualBrush(button), Opacity = .92
            }
        };
        Point start = default;
        button.PreviewMouseLeftButtonDown += (_,e) => {
            e.Handled = true;
            if (!Editing || WaitingForKey || Suspended) return;
            start = e.GetPosition(button);
            button.CaptureMouse();
        };
        button.PreviewMouseMove += (_,e) => {
            if (!button.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
            Point p = e.GetPosition(button);
            if (!ghost.IsOpen && (p-start).Length < SystemParameters.MinimumHorizontalDragDistance) return;
            ghost.HorizontalOffset = p.X-41;
            ghost.VerticalOffset = p.Y-30;
            ghost.IsOpen = true;
            e.Handled = true;
        };
        button.LostMouseCapture += (_,_) => ghost.IsOpen = false;
        button.PreviewMouseLeftButtonUp += (_,e) => {
            if (!button.IsMouseCaptured) return;
            e.Handled = true;
            Point p = e.GetPosition(button);
            bool moved = ghost.IsOpen || (p-start).Length >= SystemParameters.MinimumHorizontalDragDistance;
            button.ReleaseMouseCapture();
            if (!Editing || WaitingForKey || Suspended || !button.IsVisible) return;
            if (moved && VideoPosition?.Invoke(button.PointToScreen(p)) is int position)
                Send?.Invoke(GameCommand.Place + (int)tool, position);
        };
    }

    static void ConfigureTips(DependencyObject root)
    {
        if (root is Control control) {
            ToolTipService.SetInitialShowDelay(control, 500);
            ToolTipService.SetBetweenShowDelay(control, 0);
            ToolTipService.SetShowDuration(control, 18000);
        }
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            ConfigureTips(child);
    }

    void ResetEditor()
    {
        Manage.Visibility = Editor.Visibility = CancelEdits.Visibility =
            NameEditor.Visibility = Visibility.Collapsed;
    }

    internal void ClearState()
    {
        IsEnabled = false;
        SequenceChanged?.Invoke(null);
        Editing = false;
        discardPending = false;
        ResetEditor();
        current = 0;
        names = [];
        Profile.IsDropDownOpen = false;
        Profile.ItemsSource = null;
        Package = "";
        AppMode = false;
        AppCard.Visibility = CopySource.Visibility = Visibility.Collapsed;
        Hint.Text = "";
        stateFlags = 0;
        FullscreenBindingChanged?.Invoke(false);
    }

    internal void ApplyState(string line)
    {
        // Only parse bounded state lines from the running renderer.
        int seq = line.IndexOf(" $",StringComparison.Ordinal);
        var request = seq < 0 ? null : SequenceRequest.Read(line[(seq+2)..]);
        if (seq >= 0) line = line[..seq];
        int list = line.IndexOf(" #", StringComparison.Ordinal);
        if (list >= 0) line = line[..list];
        int marker = line.IndexOf(" @", StringComparison.Ordinal);
        // Ignore obsolete timing metadata from older renderers.
        if (marker >= 0) line = line[..marker];
        int app = line.IndexOf(" !", StringComparison.Ordinal);
        string package = app < 0 ? "" : line[(app+2)..];
        if (app >= 0) line = line[..app];
        if (package.Length > 0 && !AppLayouts.Valid(package)) return;
        var part = line.Split(' ');
        if (part.Length is < 8 or > 19 || part[0] != "MIRRA_GAME" ||
            !int.TryParse(part[1], out int flags) || !int.TryParse(part[2], out int index) ||
            index < 0 || index >= part.Length - 7 || !int.TryParse(part[3], out _) ||
            !int.TryParse(part[4], out _) || !int.TryParse(part[5], out int count)) return;
        string key;
        try {
            static string Decode(string text) => Encoding.UTF8.GetString(Convert.FromHexString(text));
            key = Decode(part[6]) switch {
                "LMB" => "Chuột trái", "RMB" => "Chuột phải",
                "MMB" => "Chuột giữa", "M4" => "Chuột 4", "M5" => "Chuột 5",
                "WhUp" => "Lăn lên", "WhDn" => "Lăn xuống", "WhLt" => "Lăn trái", "WhRt" => "Lăn phải",
                "LAL" => "Alt trái", "RAL" => "Alt phải", "LCT" => "Ctrl trái", "RCT" => "Ctrl phải",
                "LSH" => "Shift trái", "RSH" => "Shift phải", "SPC" => "Space", var other => other
            };
            var updated = part.Skip(7).Select(Decode).ToArray();
            if (!names.SequenceEqual(updated)) {
                names = updated;
                Profile.ItemsSource = names;
            }
        } catch (FormatException) { return; }

        bool wasWaiting = WaitingForKey;
        bool wasEditing = Editing;
        Editing = (flags & 2) != 0;
        bool binding = (flags & 512) != 0;
        if (!Editing || current != index) NameEditor.Visibility = Visibility.Collapsed;
        current = index;
        IsEnabled = true;
        Profile.SelectedIndex = index;
        Profile.ToolTip = "Cấu hình · " + names[index];
        stateFlags = flags;
        AppMode = app >= 0;
        Package = package;
        AppCard.Visibility = package.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AppLabel.Text = AppLayouts.Label(package);
        AppDetail.Visibility = Suspended || !HasSaved ? Visibility.Visible : Visibility.Collapsed;
        AppDetail.Text = Suspended ? "Bản nháp đang tạm dừng" : "Bản nháp chưa lưu";
        KeyboardSwitch.IsChecked = Editing ? (flags & (1 << 21)) != 0 : Mapping;
        KeyboardSwitch.IsEnabled = Editing && !Suspended && (flags & 65536) == 0;
        KeyboardHint.Visibility = binding ? Visibility.Collapsed : Visibility.Visible;
        if (!Editing || Suspended) CopySource.IsDropDownOpen = Profile.IsDropDownOpen = false;
        Profile.IsEnabled = Manage.IsEnabled = Editor.IsEnabled = NameEditor.IsEnabled = !binding && !Suspended;
        FullscreenBindingChanged?.Invoke((flags & 32768) != 0);
        AimLabel = key;
        foreach (var button in GestureTools.Children.OfType<Button>()) {
            var cmd = Enum.Parse<GameCommand>((string)button.Tag);
            button.IsEnabled = count < 96 || cmd is GameCommand.Joystick or GameCommand.Aim or GameCommand.Camera
                || (cmd == GameCommand.MouseLeft && HasLeftMouse)
                || (cmd == GameCommand.MouseRight && HasRightMouse);
        }
        DeleteProfile.IsEnabled = names.Length > 1;
        CopyProfile.IsEnabled = NewProfile.IsEnabled = names.Length < 12;
        Edit.IsEnabled = Suspended || (flags & (1 << 23)) == 0;
        Edit.ToolTip = !Edit.IsEnabled ? "Gán phím hoặc bấm × cạnh ô nhập trước khi lưu."
            : Editing ? "Lưu và trở lại trò chơi" + (binding ? "" : " (F10)") : "Mở trình chỉnh phím (F10)";
        // Leave the last set of tools intact during the slide out, then release them on hide.
        if (Editing) {
            Manage.Visibility = Editor.Visibility = CancelEdits.Visibility = Visibility.Visible;
        } else if (!IsVisible && wasEditing) ResetEditor();
        Hint.Text = (flags & 131072) != 0 ? "Chưa lưu được bố cục. Bản cũ vẫn còn. Kiểm tra quyền ghi rồi thử lưu lại."
            : Suspended ? "Quay lại ứng dụng để tiếp tục chỉnh. Lưu hoặc hủy bản nháp này để chuyển ứng dụng."
            : binding ? "Nhấn phím, chuột phải hoặc lăn bánh xe. Bấm × cạnh ô nhập để hủy gán."
            : (flags & 1024) != 0 ? "Trùng phím di chuyển hoặc xoay. Bấm đúp nhãn viền đỏ để đổi phím."
            : Editing ? count >= 96 ? "Đã đủ 96 điểm. Xóa một điểm để thêm."
                : "Bấm vùng trống để thêm phím. Giữ chuột trái và kéo để ghi vuốt. Bấm nút đã đặt để chỉnh."
            : (flags & 256) != 0 ? $"Đang xoay góc nhìn · {key} để thả chuột." + ((flags & 192) != 0 ? "\nChuột dùng các điểm chạm đã gán." : "")
            : Mapping && (flags & (1 << 22)) != 0 ? "Chuột dùng vị trí đã đặt. Nhấn F9 để dùng chuột bình thường."
            : Mapping ? $"{count} điểm chạm" + ((flags & 32) != 0 ? $"   ·   {key} để xoay góc nhìn\nChuột đang dùng bình thường." : "   ·   Chuột bình thường")
            : "Nhấn F9 để bật bàn phím" + ((flags & 32) != 0 ? $", sau đó nhấn {key} để xoay góc nhìn." : ".");
        if (wasEditing != Editing) {
            if (Editing) EnteredEditor?.Invoke();
            else LeftEditor?.Invoke();
        }
        ControlsUpdated?.Invoke();
        if (wasWaiting != WaitingForKey) BindingChanged?.Invoke();
        SequenceChanged?.Invoke(Editing && !Suspended ? request : null);
        bool pending = Editing && (flags & 65536) != 0;
        if (!pending) discardPending = false;
        else if (!discardPending) {
            discardPending = true;
            bool discard = ConfirmDiscard?.Invoke() ??
                MirraDialog.DiscardEdits().ShowFor(Window.GetWindow(this));
            if (discardPending && Editing) Send?.Invoke(GameCommand.ResolveDiscard,discard ? 1 : 0);
        }
    }
    void ChangeKeyboard(object sender, RoutedEventArgs e)
    {
        if (Editing && !Suspended)
            Send?.Invoke(GameCommand.SetKeyboard, KeyboardSwitch.IsChecked == true ? 1 : 0);
    }
    void Command(object sender, RoutedEventArgs e)
    {
        if (sender is ContentControl control && Enum.TryParse<GameCommand>(control.Tag as string,out var cmd)) {
            // Keyboard or accessibility activation places the tool at the center.
            if (GestureTools.Children.Contains(control)) Send?.Invoke(GameCommand.Place + (int)cmd,-1);
            else Send?.Invoke(cmd,1);
        }
    }
    void Choose(object sender, SelectionChangedEventArgs e)
    {
        int index = Profile.SelectedIndex;
        if (index >= 0 && index != current) Send?.Invoke(GameCommand.Select,index);
    }
    void NameProfile(object sender, RoutedEventArgs e)
    {
        if (sender == NewProfile) { AddLayout(1); return; }
        NameInput.Text = names[current];
        NameEditor.Visibility = Visibility.Visible;
        Motion.Enter(NameEditor, y: -5, ms: 150);
        NameInput.Focus();
        NameInput.SelectAll();
    }
    void NameKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) CommitName(sender,e);
        else if (e.Key == Key.Escape) Send?.Invoke(GameCommand.RequestDiscard,0);
        else return;
        e.Handled = true;
    }
    void CancelName(object sender, RoutedEventArgs e) => NameEditor.Visibility = Visibility.Collapsed;
    void CommitName(object sender, RoutedEventArgs e)
    {
        var name = NameInput.Text.Trim();
        var bytes = Encoding.UTF8.GetBytes(name);
        if (name == names[current]) { CancelName(sender,e); return; }
        string? problem = name.Length == 0 ? "Nhập tên cho cấu hình trước khi lưu."
            : names.Contains(name,StringComparer.OrdinalIgnoreCase) ? $"Tên “{name}” đã được dùng. Hãy chọn tên khác."
            : name.Any(char.IsControl) || name.Contains('[') || name.Contains(']') ? "Hãy bỏ dấu ngoặc vuông và ký tự điều khiển trong tên."
            : bytes.Length > 31 ? "Hãy rút ngắn tên cấu hình. Tên có thể dài tối đa 31 byte UTF-8."
            : null;
        if (problem != null) {
            MirraDialog.Notice(problem,"Tên cấu hình không hợp lệ").ShowFor(Window.GetWindow(this));
            NameInput.Focus();
            NameInput.SelectAll();
            return;
        }
        Send?.Invoke(GameCommand.StartName,0);
        foreach (byte b in bytes) Send?.Invoke(GameCommand.NameByte,b);
        Send?.Invoke(GameCommand.SaveName,0);
        CancelName(sender,e);
    }

    record Source(string Label, string Package, int Index)
    {
        public override string ToString() => Label;
    }
    void CopyLayout(object sender, RoutedEventArgs e)
    {
        var choices = new System.Collections.Generic.List<Source> { new("Nhân bản " + LayoutName, "", current) };
        try {
            foreach (var app in AppLayouts.Read(AppLayouts.Folder).Where(a => a.Package != Package))
                for (int i = 0; i < app.Names.Length; ++i)
                    choices.Add(new(app.Names[i] + "  ·  " + app, app.Package, i));
        } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) {
            Hint.Text = "Không đọc được bố cục của ứng dụng khác.";
        }
        CopySource.ItemsSource = choices;
        CopySource.SelectedIndex = -1;
        CopySource.Visibility = Visibility.Visible;
        CopySource.UpdateLayout();
        CopySource.IsDropDownOpen = true;
    }
    void CopyClosed(object? sender, EventArgs e) => CopySource.Visibility = Visibility.Collapsed;
    void ChooseCopy(object sender, SelectionChangedEventArgs e)
    {
        if (CopySource.SelectedItem is Source source && Editing && !Suspended) AddLayout(2,source);
    }
    void AddLayout(int mode, Source? source = null)
    {
        NameEditor.Visibility = Visibility.Collapsed;
        string name = Enumerable.Range(1,13).Select(i => "Unname-" + i)
            .First(n => !names.Contains(n,StringComparer.OrdinalIgnoreCase));
        Send?.Invoke(GameCommand.StartName,0);
        foreach (char c in name) Send?.Invoke(GameCommand.NameByte,c);
        if (source == null || source.Package.Length == 0) {
            Send?.Invoke(GameCommand.SaveName,mode);
        } else {
            Send?.Invoke(GameCommand.AppStart,source.Package.Length);
            foreach (char c in source.Package) Send?.Invoke(GameCommand.AppByte,c);
            Send?.Invoke(GameCommand.ImportLayout,source.Index);
        }
    }
    void ConfirmLayoutChange(GameCommand command)
    {
        var target = (Package, current, LayoutName);
        var dialog = command == GameCommand.Delete ? MirraDialog.DeleteLayout(LayoutName)
                                                   : MirraDialog.ResetLayout(LayoutName);
        // The device can disconnect or switch apps while the dialog is open.
        if (dialog.ShowFor(Window.GetWindow(this)) && Editing && !Suspended &&
            !WaitingForKey && target == (Package, current, LayoutName))
            Send?.Invoke(command,0);
    }
    void Delete(object sender,RoutedEventArgs e) => ConfirmLayoutChange(GameCommand.Delete);
    void ResetProfile(object sender,RoutedEventArgs e) => ConfirmLayoutChange(GameCommand.Reset);
}
