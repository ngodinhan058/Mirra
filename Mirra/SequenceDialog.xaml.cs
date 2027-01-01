using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Mirra;

public partial class SequenceDialog : Window
{
    readonly List<TouchStep> steps = [];
    readonly VideoHost video;
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    readonly Stack<int> recordedLengths = new();
    internal SequenceRequest Request { get; private set; }
    bool recording, editingCode, updating;
    int loops;
    long started, previousEnd;
    Point start;
    Line? path;
    static readonly Brush Accent = Brushes.Turquoise;

    internal SequenceDialog(SequenceRequest request, VideoHost video)
    {
        InitializeComponent();
        this.video = video;
        Request = request;
        CaptureArea.SizeChanged += (_,_) => DrawSteps();
        Title = Heading.Text = request.Macro ? "Macro" : "Script";
        loops = request.Loops;
        editingCode = !request.Macro;
        recording = request.Macro;
        if (!request.Macro && request.Steps.Length == 0) {
            Code.Text = "tap 25 50\nwait 250\nswipe 35 60 75 60 300";
            Code.SelectAll();
        } else Code.Text = string.Join("\n",request.Steps.Select(s => s.Code));
        Refresh();
        Loaded += (_,_) => {
            AlignFrame(Request);
            if (editingCode) Code.Focus();
        };
    }

    // The transparent owner-sized window sits above SDL. Use physical screen
    // coordinates for the letterboxed video, even at fractional Windows DPI.
    internal void AlignFrame(SequenceRequest request)
    {
        Request = request;
        if (!IsLoaded || !video.IsVisible) return;
        var origin = video.PointToScreen(new Point());
        var r = request.Frame;
        var a = PointFromScreen(new Point(origin.X+r.X,origin.Y+r.Y));
        var b = PointFromScreen(new Point(origin.X+r.Right,origin.Y+r.Bottom));
        CaptureArea.Margin = new Thickness(a.X,a.Y,0,0);
        CaptureArea.Width = b.X-a.X;
        CaptureArea.Height = b.Y-a.Y;
        if (CaptureArea.IsMouseCaptured) CaptureArea.ReleaseMouseCapture();
        DrawSteps();
    }

    void Refresh()
    {
        if (updating) return;
        string? error = TouchStep.Parse(Code.Text,steps);
        bool empty = string.IsNullOrWhiteSpace(Code.Text);
        Record.Content = recording ? "Dừng ghi" : "Ghi thêm";
        Record.SetResourceReference(BackgroundProperty,recording ? "DangerSurface" : "Subtle");
        Record.SetResourceReference(ForegroundProperty,recording ? "Danger" : "Blue");
        Mode.Content = editingCode ? "Các bước" : "Sửa lệnh";
        Mode.IsEnabled = !editingCode || error == null || empty;
        UndoStep.IsEnabled = editingCode ? Code.CanUndo : steps.Count > 0;
        Log.Visibility = editingCode ? Visibility.Collapsed : Visibility.Visible;
        Empty.Visibility = !editingCode && empty ? Visibility.Visible : Visibility.Collapsed;
        Code.Visibility = Syntax.Visibility = editingCode ? Visibility.Visible : Visibility.Collapsed;
        CaptureArea.Cursor = recording ? Cursors.Cross : Cursors.Arrow;
        Intro.Text = recording
            ? "Bấm, giữ hoặc kéo trên khung chiếu. Mirra ghi cả khoảng nghỉ và không gửi thao tác vào game."
            : editingCode ? "Mỗi dòng một lệnh. Tọa độ X, Y theo % từ góc trên trái. Thời gian tính bằng mili giây."
            : "Chọn Ghi thêm để nối thao tác hoặc Sửa lệnh để chỉnh thời gian và vị trí.";
        Apply.IsEnabled = error == null;
        Counter.Text = $"{steps.Count} / {TouchStep.Limit} bước";
        LoopCount.Text = loops.ToString();
        Minus.IsEnabled = loops > 1;
        Plus.IsEnabled = loops < 20;
        Status.SetResourceReference(TextBlock.ForegroundProperty,error != null && !empty ? "Danger" : "Muted");
        Status.Text = error ?? $"Tổng {steps.Sum(s=>s.Ms)*loops/1000d:0.##} giây · Bấm lại phím để dừng.";
        if (!editingCode) {
            Timeline.Children.Clear();
            int i = 0;
            foreach (var s in steps) {
                var row = new DockPanel { Margin=new Thickness(2,5,6,5) };
                var time = new TextBlock { Text=$"{s.Ms} ms", FontSize=12 };
                time.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                DockPanel.SetDock(time,Dock.Right);
                row.Children.Add(time);
                string position = s.Kind==StepKind.Wait ? "" : $"  {TouchStep.Coord(s.X)} · {TouchStep.Coord(s.Y)}";
                var label = new TextBlock { Text=$"{++i:00}   {s.Label}{position}", FontSize=13, ToolTip=s.Code };
                label.SetResourceReference(TextBlock.ForegroundProperty,s.Kind==StepKind.Wait ? "Muted" : "Ink");
                row.Children.Add(label);
                Timeline.Children.Add(row);
            }
            Log.ScrollToEnd();
        }
        DrawSteps();
    }

    void DrawSteps()
    {
        CaptureArea.Children.Clear();
        if (CaptureArea.Width <= 0 || CaptureArea.Height <= 0) return;
        Point Position(int x,int y) {
            var p = Request.Transform(new Point(x/10000d,y/10000d));
            return new Point(p.X*CaptureArea.Width,p.Y*CaptureArea.Height);
        }
        for (int i=0; i<steps.Count; i++) {
            var step = steps[i];
            if (step.Kind == StepKind.Wait) continue;
            var p = Position(step.X,step.Y);
            if (step.Kind == StepKind.Swipe) {
                var end = Position(step.Ex,step.Ey);
                CaptureArea.Children.Add(new Line { X1=p.X,Y1=p.Y,X2=end.X,Y2=end.Y,Stroke=Accent,StrokeThickness=2 });
                var tip = new Ellipse { Width=9,Height=9,Fill=Accent };
                Canvas.SetLeft(tip,end.X-4.5); Canvas.SetTop(tip,end.Y-4.5);
                CaptureArea.Children.Add(tip);
            }
            var badge = new Border {
                Width=26,Height=26,CornerRadius=new CornerRadius(13),Background=Brushes.MidnightBlue,
                BorderBrush=Accent,BorderThickness=new Thickness(1.5),IsHitTestVisible=false,
                Child = new TextBlock { Text=(i+1).ToString(),Foreground=Brushes.White,FontWeight=FontWeights.SemiBold,
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center }
            };
            Canvas.SetLeft(badge,Math.Clamp(p.X-13,0,Math.Max(0,CaptureArea.Width-26)));
            Canvas.SetTop(badge,Math.Clamp(p.Y-13,0,Math.Max(0,CaptureArea.Height-26)));
            CaptureArea.Children.Add(badge);
        }
    }

    void ChangeLoops(object sender,RoutedEventArgs e) {
        loops = Math.Clamp(loops+(sender==Plus ? 1 : -1),1,20);
        Refresh();
    }
    void ToggleRecord(object sender,RoutedEventArgs e) {
        if (!recording && !Apply.IsEnabled && !string.IsNullOrWhiteSpace(Code.Text)) { Code.Focus(); return; }
        recording = !recording;
        if (recording) editingCode = false;
        previousEnd = 0;
        Refresh();
    }
    void ToggleMode(object sender,RoutedEventArgs e) {
        editingCode = !editingCode;
        recording = false;
        previousEnd = 0;
        Refresh();
        if (editingCode) Code.Focus();
    }
    void CodeChanged(object sender,TextChangedEventArgs e) {
        if (!updating) { previousEnd = 0; recordedLengths.Clear(); Refresh(); }
    }
    void Undo(object sender,RoutedEventArgs e) {
        previousEnd = 0;
        if (editingCode) { Code.Undo(); return; }
        if (steps.Count == 0) return;
        // Remove only the delay recorded with this stroke, preserving manual waits.
        int length = recordedLengths.TryPop(out int n) ? n : steps.Count-1;
        steps.RemoveRange(length,steps.Count-length);
        WriteSteps();
    }
    void WriteSteps() {
        updating = true;
        Code.Text = string.Join("\n",steps.Select(s=>s.Code));
        updating = false;
        Refresh();
    }
    void StartStroke(object sender,MouseButtonEventArgs e)
    {
        if (!recording || !CaptureArea.CaptureMouse()) return;
        start = e.GetPosition(CaptureArea);
        started = clock.ElapsedMilliseconds;
        path = new Line { X1=start.X,Y1=start.Y,X2=start.X,Y2=start.Y,Stroke=Accent,StrokeThickness=3 };
        CaptureArea.Children.Add(path);
        e.Handled = true;
    }
    void FollowStroke(object sender,MouseEventArgs e) {
        if (path == null) return;
        var p = e.GetPosition(CaptureArea);
        path.X2=p.X; path.Y2=p.Y;
    }
    void LostStroke(object sender,MouseEventArgs e) {
        if (path != null) CaptureArea.Children.Remove(path);
        path = null;
    }
    void EndStroke(object sender,MouseButtonEventArgs e)
    {
        if (path == null) return;
        var end = e.GetPosition(CaptureArea);
        CaptureArea.ReleaseMouseCapture();
        AppendStroke(start,end,started,clock.ElapsedMilliseconds);
    }

    internal void AppendStroke(Point from,Point to,long down,long up)
    {
        int delay = previousEnd==0 ? 0 : (int)Math.Clamp(down-previousEnd,0,30000);
        if (steps.Count + (delay > 0 ? 2 : 1) > TouchStep.Limit) {
            Status.Text = "Đã đủ bước. Hãy hoàn tác hoặc chỉnh lệnh.";
            return;
        }
        Point Device(Point p) => Request.Transform(new Point(Math.Clamp(p.X/CaptureArea.Width,0,1),
            Math.Clamp(p.Y/CaptureArea.Height,0,1)),true);
        int Unit(double v) => (int)Math.Round(v*10000);
        var a = Device(from);
        var b = Device(to);
        int ms = (int)Math.Clamp(up-down,1,30000);
        recordedLengths.Push(steps.Count);
        if (delay > 0) steps.Add(new(StepKind.Wait,delay));
        steps.Add((from-to).Length>5
            ? new(StepKind.Swipe,ms,Unit(a.X),Unit(a.Y),Unit(b.X),Unit(b.Y))
            : new(StepKind.Hold,ms,Unit(a.X),Unit(a.Y)));
        previousEnd = up;
        WriteSteps();
    }

    void ApplySequence(object sender,RoutedEventArgs e)
    {
        if (!Apply.IsEnabled) return;
        if (Request.Submit(video.SendGameCommand,steps,loops)) DialogResult = true;
        else Status.Text = "Chưa gửi được các bước. Thử lại khi kết nối ổn định.";
    }
    void OnKey(object sender,KeyEventArgs e) {
        if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; }
    }
}

public partial class MainWindow
{
    SequenceDialog? sequenceDialog;

    void EditSequence(SequenceRequest? request)
    {
        if (sequenceDialog != null) {
            if (request == null || sequenceDialog.Request.Token != request.Token) sequenceDialog.Close();
            else sequenceDialog.AlignFrame(request);
            return;
        }
        if (request == null || !videoReady || stopping || !IsVisible) return;
        var child = Video.Child;
        var dialog = new SequenceDialog(request,Video) { Owner=this,Width=ActualWidth,Height=ActualHeight };
        sequenceDialog = dialog;
        try {
            if (dialog.ShowDialog() != true && child != 0 && child == Video.Child)
                Video.SendGameCommand(GameCommand.SequenceCancel,request.Token);
        } finally {
            sequenceDialog = null;
            FocusGame();
        }
    }
}
