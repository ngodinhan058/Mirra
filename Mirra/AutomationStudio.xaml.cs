using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Mirra;

internal partial class AutomationStudio : Window
{
    static readonly string Draft = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Mirra","Automation","draft.json");
    const string Filter = "Kịch bản Mirra (*.mirra.json)|*.mirra.json|JSON (*.json)|*.json";
    AutomationProject project = AutomationProject.Example();
    CancellationTokenSource? current;
    string? serial;
    bool closed;
    int? runningBlock;
    readonly bool testing;

    internal AutomationStudio(bool test = false)
    {
        testing = test;
        InitializeComponent();
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        if (!test && File.Exists(Draft)) {
            try { project=AutomationProject.Load(Draft); }
            catch (Exception e) {
                Log("Không đọc được bản nháp. " + e.Message);
                try { File.Copy(Draft, Draft+"."+DateTime.Now.Ticks+".bak"); }
                catch { testing=true; Log("Không tự lưu được. Hãy dùng Lưu thành…"); }
            }
        }
        BuildTools();
        BuildSnippets();
        RefreshProject();
        Attach(null);
        Closed += (_,_) => {
            current?.Cancel();
            if (!testing) {
                try { Store(Draft); }
                catch (Exception e) { MessageBox.Show(e.Message,"Không lưu được bản nháp"); }
            }
            closed=true;
        };
    }

    internal void Attach(string? id)
    {
        if (serial != id) {
            current?.Cancel();
            SetFrame(null);
        }
        serial=id;
        Connection.Text = serial == null ? "Ngoại tuyến" : "Đã kết nối  ·  " + id;
        Connection.ToolTip=Play.ToolTip=serial==null ? "Chiếu điện thoại qua USB hoặc Wi-Fi để chạy." : "Chạy · F5";
        DevicePill.SetResourceReference(Border.BackgroundProperty,serial==null?"Subtle":"StatusSurface");
        DeviceDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,serial==null?"Muted":"StatusText");
        UpdateActions();
    }

    void RefreshProject()
    {
        Code.Text=project.Script;
        UpdateSamples();
        selected=project.Nodes.First(b=>b.Kind == Operation.Start);
        SelectTab(FlowTab);
        FitNodes();
    }
    void Switch(object sender,RoutedEventArgs e) => SelectTab((Button)sender);
    void SelectTab(Button tab)
    {
        if (tab!=FlowTab && LibraryColumn.Width.Value==0) TogglePanels(this,new());
        foreach (var b in new[]{FlowTab,CodeTab,VisionTab}) b.Tag = b==tab ? "selected" : null;
        Flow.Visibility = tab==FlowTab ? Visibility.Visible : Visibility.Collapsed;
        CodePage.Visibility = tab==CodeTab ? Visibility.Visible : Visibility.Collapsed;
        VisionPage.Visibility = tab==VisionTab ? Visibility.Visible : Visibility.Collapsed;
        link=null;
        Hint.Text=tab==FlowTab ? "Kéo khối vào bảng. Bấm đầu ra rồi chọn khối đích." :
            tab==CodeTab ? "TypeScript chạy độc lập hoặc qua khối TypeScript trong Blueprint." :
            "Chỉ vùng lưu làm mẫu được ghi vào kịch bản.";
        if (tab==FlowTab) { SelectBlock(selected); Draw(); }
        UpdateActions();
    }

    void UpdateActions()
    {
        bool idle = current==null;
        Busy.Visibility=idle?Visibility.Collapsed:Visibility.Visible;
        Editor.IsEnabled = Files.IsEnabled = FlowTab.IsEnabled = CodeTab.IsEnabled = VisionTab.IsEnabled = idle;
        Stop.IsEnabled=!idle;
        Stop.Visibility=idle && VisionPage.Visibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        ImageButtons();
        Capture.IsEnabled=serial!=null;
        Play.Visibility = VisionPage.Visibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Play.Content=Flow.Visibility==Visibility.Visible ? "▶  Chạy Blueprint" : "▶  Chạy TypeScript";
        Play.IsEnabled=idle && serial!=null;
    }

    void Log(string text)
    {
        if (closed) return;
        LogHint.Visibility=Visibility.Collapsed;
        if (Output.Text.Length>20000) Output.Text=Output.Text[^12000..];
        Output.AppendText($"{DateTime.Now:HH:mm:ss}   {text}\n");
        Output.ScrollToEnd();
    }

    void ClearLog(object sender,RoutedEventArgs e) { Output.Clear(); LogHint.Visibility=Visibility.Visible; }
    void Cancel(object sender,RoutedEventArgs e) => current?.Cancel();

    async Task Work(Func<CancellationToken,Action?> job)
    {
        if (current != null) return;
        using var source = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        current=source;
        UpdateActions();
        try {
            var finish = await Task.Run(()=>job(source.Token),source.Token);
            source.Token.ThrowIfCancellationRequested();
            if (!closed) finish?.Invoke();
        } catch (Exception) when (source.IsCancellationRequested) { Log("Đã dừng hoặc hết 10 phút."); }
        catch (Exception error) { Log("Lỗi · " + error.GetBaseException().Message); }
        finally {
            current=null;
            runningBlock=null;
            Highlight();
            UpdateActions();
        }
    }
    async void Run(object sender,RoutedEventArgs e)
    {
        if (serial==null || current!=null || Play.Visibility!=Visibility.Visible) return;
        bool blueprint=Flow.Visibility==Visibility.Visible;
        if (LibraryColumn.Width.Value==0) TogglePanels(this,new());
        project.Script=Code.Text;
        var device=new AdbAutomation(serial);
        Log(blueprint ? "Đang chạy Blueprint…" : "Đang chạy TypeScript…");
        await Work(token => {
            using var runner=new AutomationRun(project,device,token,msg=>Dispatcher.Invoke(()=>Log(msg)));
            runner.Started=id=>Dispatcher.Invoke(()=>{
                runningBlock=id;
                Highlight();
            });
            if (blueprint) runner.Blueprint(); else runner.Script();
            return ()=>Log("Đã chạy xong.");
        });
    }
    async void CheckCode(object sender,RoutedEventArgs e)
    {
        var code=Code.Text;
        await Work(token => {
            AutomationRun.Compile(code,token);
            return ()=>Log("Cú pháp hợp lệ. Chưa chạy mã.");
        });
    }
    void Keys(object sender,KeyEventArgs e)
    {
        if (e.Key==Key.Escape) {
            current?.Cancel();
            if (link!=null) SelectTab(FlowTab);
        } else if (e.Key==Key.Home && Flow.IsVisible && Keyboard.FocusedElement is not TextBox) FitNodes();
        else if (e.Key==Key.F4 && Keyboard.Modifiers==ModifierKeys.None && Flow.IsVisible && current==null) TogglePanels(this,new());
        else if (e.Key==Key.F5 && Play.IsEnabled) Run(this,new());
        else if (e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control && current==null) SaveProject(this,new());
        else return;
        e.Handled=true;
    }
    void Store(string path)
    {
        project.Script=Code.Text;
        project.Save(path);
    }
    bool ReplaceDraft() => MessageBox.Show(this,"Thay bản nháp hiện tại? Dùng “Lưu thành…” trước nếu cần giữ một bản riêng.",
        "Tự động hóa",MessageBoxButton.OKCancel, MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;
    void NewProject(object sender,RoutedEventArgs e)
    {
        if (!ReplaceDraft()) return;
        ProjectName.Text="Bản nháp";
        project=new() { Nodes=[new(){Id=1,Kind=Operation.Start,Left=22,Top=38}] };
        RefreshProject();
    }
    void SaveProject(object sender,RoutedEventArgs e)
    {
        var dialog=new SaveFileDialog { Filter=Filter,FileName="Kịch bản.mirra.json",DefaultExt=".mirra.json" };
        if (dialog.ShowDialog(this)!=true) return;
        try { Store(dialog.FileName); ProjectName.Text=Path.GetFileName(dialog.FileName); Log("Đã lưu " + dialog.FileName); }
        catch (Exception error) { Log(error.Message); }
    }
    void OpenProject(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog { Filter=Filter };
        if (dialog.ShowDialog(this)!=true) return;
        try {
            var opened=AutomationProject.Load(dialog.FileName);
            if (!ReplaceDraft()) return;
            project=opened;
            ProjectName.Text=Path.GetFileName(dialog.FileName);
            selected=null;
            RefreshProject();
            Log("Đã mở " + dialog.FileName + ". Kiểm tra các thao tác và mã trước khi chạy.");
        } catch (Exception error) { Log(error.Message); }
    }
}
