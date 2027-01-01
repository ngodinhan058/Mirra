using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Mirra;

public partial class MirraDialog : Window
{
    bool finishing;

    internal MirraDialog(string title, string message, string action, string icon,
                         string? cancel = "Hủy", bool destructive = false)
    {
        InitializeComponent();
        Title = Heading.Text = title;
        Message.Text = message;
        Glyph.Text = icon;
        Accept.Content = action;
        Cancel.Content = cancel;
        if (cancel == null) Cancel.Visibility = Visibility.Collapsed;
        if (destructive) {
            Badge.SetResourceReference(Border.BackgroundProperty, "DangerSurface");
            Glyph.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            Accept.Background = new SolidColorBrush(Color.FromRgb(189,40,73));
        }
        var first = cancel == null ? Accept : Cancel;
        first.IsDefault = true;
        Loaded += (_,_) => { first.Focus(); Motion.Enter(Preview, y: 5, ms: 130); };
    }

    internal static MirraDialog DiscardEdits() => new("Bỏ các thay đổi?",
        "Mirra sẽ khôi phục tất cả cấu hình về lúc bạn bắt đầu chỉnh sửa. Những thay đổi chưa lưu sẽ bị mất.",
        "Bỏ thay đổi", "\uE7A7", "Tiếp tục chỉnh", destructive: true);

    internal static MirraDialog ResetLayout(string name) => new("Đặt lại phím mặc định?",
        $"Mirra sẽ thay các phím trong cấu hình “{name}” bằng bộ phím mặc định. Các cấu hình khác vẫn giữ nguyên.",
        "Đặt lại", "\uE7A7", destructive: true);

    internal static MirraDialog DeleteLayout(string name) => new("Xóa cấu hình?",
        $"Mirra sẽ xóa cấu hình “{name}” cùng tất cả các phím đã gán trong cấu hình này.",
        "Xóa cấu hình", "\uE74D", destructive: true);

    internal static MirraDialog Notice(string message, string title = "Thông báo") =>
        new(title, message, "Đã hiểu", "\uE946", cancel: null);

    internal bool ShowFor(Window? owner)
    {
        // Cover the native SDL child as well as the WPF controls.
        if (owner is { IsVisible: true } && owner.WindowState != WindowState.Minimized) {
            Owner = owner;
            Width = owner.ActualWidth;
            Height = owner.ActualHeight;
        } else {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            MaxHeight = SystemParameters.WorkArea.Height;
            SizeToContent = SizeToContent.Height;
        }
        return ShowDialog() == true;
    }

    void DialogKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (!e.IsRepeat) Finish(false);
    }
    void CancelClick(object sender, RoutedEventArgs e) => Finish(false);
    void AcceptClick(object sender, RoutedEventArgs e) => Finish(true);

    void Finish(bool accepted)
    {
        if (finishing) return;
        finishing = true;
        Backdrop.IsHitTestVisible = false;
        Motion.FadeOut(Backdrop, 105, () => {
            if (IsVisible) DialogResult = accepted;
        });
    }
}
