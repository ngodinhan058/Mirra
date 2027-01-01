using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Mirra;

internal partial class AutomationStudio
{
    Block? selected;
    (Block From,bool Miss)? link;
    const double CardWidth=182, CardHeight=116;

    void BuildTools()
    {
        foreach (var kind in Enum.GetValues<Operation>().Skip(1)) {
            if (kind is Operation.Image or Operation.Match or Operation.Wait) {
                var group = new TextBlock { Text=kind switch { Operation.Image=>"NHẬN DIỆN",Operation.Match=>"THAO TÁC",_=>"ĐIỀU KHIỂN" },
                    FontSize=11,FontWeight=FontWeights.SemiBold,Margin=new(8,12,0,5) };
                group.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                Tools.Children.Add(group);
            }
            var button=new Button { Content=LabelFor(new Block{Kind=kind}), Height=35,
                Background=Brushes.Transparent, Padding=new(5,0,5,0), HorizontalContentAlignment=HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(button,new Block{Kind=kind}.Name);
            Tools.Children.Add(button);
            Point down=default;
            button.PreviewMouseLeftButtonDown+=(_,e)=>down=e.GetPosition(button);
            button.PreviewMouseMove+=(_,e)=>{
                if (!button.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed ||
                    (e.GetPosition(button)-down).Length<6) return;
                button.ReleaseMouseCapture();
                DragDrop.DoDragDrop(button,new DataObject("Mirra.Block",kind.ToString()),DragDropEffects.Copy);
            };
            button.Click+=(_,_)=>{
                var origin=Viewport.TranslatePoint(new Point(18,18),Board);
                var p=new Point(Math.Clamp(origin.X,18,3800),Math.Clamp(origin.Y,18,2800));
                while (p.Y<2800 && project.Nodes.Any(b=>Math.Abs(b.Left-p.X)<CardWidth && Math.Abs(b.Top-p.Y)<CardHeight))
                    p.Y+=140;
                AddBlock(kind,p);
                FitNodes();
            };
        }
    }

    void DropBlock(object sender,DragEventArgs e)
    {
        if (e.Data.GetData("Mirra.Block") is string s && Enum.TryParse<Operation>(s,out var op) &&
            Enum.IsDefined(op) && op!=Operation.Start) AddBlock(op,e.GetPosition(Board)-new Vector(75,22));
    }

    void AddBlock(Operation op,Point p)
    {
        if (project.Nodes.Count>=200) { Log("Tối đa 200 khối."); return; }
        int id=Enumerable.Range(1,201).First(i=>project.Nodes.All(n=>n.Id!=i));
        var block=new Block { Id=id, Kind=op, Left=Math.Clamp(p.X,-780,4560), Top=Math.Clamp(p.Y,-630,3500),
            Value=op==Operation.Image ? project.Images.Keys.FirstOrDefault()??"" : op==Operation.Text ? "OK" : "" };
        autoFit=false;
        project.Nodes.Add(block);
        SelectBlock(block);
        Draw();
    }

    void ClearSelection(object sender,MouseButtonEventArgs e)
    {
        if (e.OriginalSource!=Paper) return;
        panFrom=e.GetPosition(Viewport);
        panOffset=new Vector(Viewport.HorizontalOffset,Viewport.VerticalOffset);
        Viewport.CaptureMouse();
        Viewport.Cursor=Cursors.ScrollAll;
        SelectBlock(null);
        e.Handled=true;
    }

    void Draw()
    {
        BlockCount.Text=$"{project.Nodes.Count} khối";
        Cards.Children.Clear();
        DrawWires();
        foreach (var b in project.Nodes) {
            var stack=new StackPanel();
            var card=new Border { Child=stack, Width=CardWidth,Height=CardHeight, CornerRadius=new(12),
                Padding=new(10,9,10,5),BorderThickness=new(2), Cursor=Cursors.SizeAll, Tag=b };
            Canvas.SetLeft(card,b.Left);
            Canvas.SetTop(card,b.Top);
            Cards.Children.Add(card);
            card.SetResourceReference(Border.BackgroundProperty,"Surface");
            stack.Children.Add(LabelFor(b,true));
            var detail=new TextBlock { Text=b.Detail, FontSize=12,
                TextTrimming=TextTrimming.CharacterEllipsis, Margin=new(2,6,0,8), ToolTip=b.Detail };
            detail.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            stack.Children.Add(detail);
            var ports=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
            stack.Children.Add(ports);
            void Port(string title,bool miss)
            {
                var button=new Button { Content=title,FontSize=12,Height=29, Padding=new(7,0,7,0),
                    ToolTip="Kéo tới khối đích hoặc bấm để nối · Chuột phải để ngắt" };
                button.SetResourceReference(Control.BackgroundProperty,miss?"CautionSurface":b.Branch?"StatusSurface":"EditBackground");
                button.SetResourceReference(Control.ForegroundProperty,miss?"Caution":b.Branch?"StatusText":"Blue");
                Line? preview=null;
                button.PreviewMouseMove+=(_,e)=>{
                    if (!button.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed) return;
                    var p=e.GetPosition(Board);
                    if (preview==null) {
                        preview=new Line { X1=b.Left+CardWidth, Y1=b.Top+(miss?95:78),
                            Stroke=button.Foreground, StrokeThickness=2, StrokeDashArray=new() { 3,2 }, IsHitTestVisible=false };
                        Board.Children.Add(preview);
                    }
                    preview.X2=p.X;
                    preview.Y2=p.Y;
                };
                button.LostMouseCapture+=(_,_)=>{
                    if (preview!=null) Board.Children.Remove(preview);
                    preview=null;
                };
                button.PreviewMouseLeftButtonUp+=(_,e)=>{
                    if (preview==null) return;
                    var point=e.GetPosition(Board);
                    var to=project.Nodes.LastOrDefault(n=>n!=b && n.Kind!=Operation.Start &&
                        new Rect(n.Left,n.Top,CardWidth,CardHeight).Contains(point));
                    if (to==null) return;
                    button.ReleaseMouseCapture();
                    if (miss) b.Miss=to.Id; else b.Next=to.Id;
                    SelectBlock(b);
                    DrawWires();
                    e.Handled=true;
                };
                button.Click+=(_,_)=>{
                    SelectBlock(b);
                    link=(b,miss);
                    Hint.Text=$"Từ #{b.Id} · {title}   →   Bấm khối đích. Esc để hủy.";
                };
                button.MouseRightButtonUp+=(_,e)=>{
                    if (miss) b.Miss=null; else b.Next=null;
                    SelectBlock(b);
                    DrawWires();
                    e.Handled=true;
                };
                ports.Children.Add(button);
            }
            if (b.Branch) { Port("Có  →",false); Port("Không  →",true); }
            else if (b.Kind!=Operation.End) Port("Tiếp  →",false);

            Point anchor=default;
            card.MouseLeftButtonDown+=(_,e)=>{
                e.Handled=true;
                if (link is { } port) {
                    if (port.From==b || b.Kind==Operation.Start) { Log("Chọn một khối đích khác khối nguồn và Bắt đầu."); return; }
                    if (port.Miss) port.From.Miss=b.Id; else port.From.Next=b.Id;
                    SelectBlock(b);
                    DrawWires();
                    return;
                }
                SelectBlock(b);
                anchor=e.GetPosition(card);
                card.CaptureMouse();
            };
            card.MouseMove+=(_,e)=>{
                if (!card.IsMouseCaptured || e.LeftButton!=MouseButtonState.Pressed) return;
                autoFit=false;
                var delta=e.GetPosition(Board)-anchor;
                b.Left=Math.Clamp(delta.X,-780,4560);
                b.Top=Math.Clamp(delta.Y,-630,3500);
                Canvas.SetLeft(card,b.Left);
                Canvas.SetTop(card,b.Top);
                DrawWires();
            };
            card.MouseLeftButtonUp+=(_,_)=>card.ReleaseMouseCapture();
        }
        Highlight();
    }

    void Highlight()
    {
        foreach (Border card in Cards.Children) {
            bool running=((Block)card.Tag).Id==runningBlock;
            bool on=runningBlock==null && card.Tag==selected;
            card.SetResourceReference(Border.BackgroundProperty,running?"StatusSurface":"Surface");
            card.SetResourceReference(Border.BorderBrushProperty,running?"StatusText":on?"Blue":"FieldLine");
            Panel.SetZIndex(card,on || running?1:0);
        }
    }

    void DrawWires()
    {
        Wires.Children.Clear();
        foreach (var b in project.Nodes) {
            void Line(int? id, bool miss)
            {
                if (id==null || project.Nodes.FirstOrDefault(n=>n.Id==id) is not Block dest) return;
                var color=miss?"Caution":b.Branch?"StatusText":"Blue";
                var a=new Point(b.Left+CardWidth,b.Top+(miss?95:78));
                var z=new Point(dest.Left,dest.Top+39);
                bool below=dest.Top>b.Top+CardHeight+20 && Math.Abs(dest.Left-b.Left)<CardWidth;
                if (below) {
                    a=new Point(b.Left+CardWidth*(miss ? .74 : .5),b.Top+CardHeight);
                    z=new Point(dest.Left+CardWidth*.5,dest.Top);
                }
                var shape=new PathFigure { StartPoint=a, IsFilled=false };
                if (below)
                    shape.Segments.Add(new BezierSegment(new(a.X,(a.Y+z.Y)/2),new(z.X,(a.Y+z.Y)/2),z,true));
                else if (z.X>a.X+20)
                    shape.Segments.Add(new BezierSegment(new((a.X+z.X)/2,a.Y),new((a.X+z.X)/2,z.Y),z,true));
                else {
                    double via=dest.Top>=b.Top ? b.Top+CardHeight+14 : b.Top-14;
                    shape.Segments.Add(new PolyLineSegment(new PointCollection {
                        new(a.X+12,a.Y),new(a.X+12,via),new(z.X-12,via),new(z.X-12,z.Y),z },true));
                }
                var wire=new Path { Data=new PathGeometry([shape]),StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round };
                wire.SetResourceReference(Shape.StrokeProperty,color);
                Wires.Children.Add(wire);
                var dot=new Ellipse { Width=8,Height=8 };
                dot.SetResourceReference(Shape.FillProperty,color);
                Canvas.SetTop(dot,a.Y-4);
                Canvas.SetLeft(dot,a.X-4);
                Wires.Children.Add(dot);
                var arrow=new Polygon { Points=below ?
                    new() { z,new(z.X-5,z.Y-8),new(z.X+5,z.Y-8) } :
                    new() { z,new(z.X-8,z.Y-5),new(z.X-8,z.Y+5) } };
                arrow.SetResourceReference(Shape.FillProperty,color);
                Wires.Children.Add(arrow);
            }
            Line(b.Next,false);
            if (b.Branch) Line(b.Miss,true);
        }
    }

    void SelectBlock(Block? b)
    {
        selected=b;
        link=null;
        Hint.Text="Kéo từ nút đầu ra đến khối đích để nối.";
        Highlight();
        Inspector.Children.Clear();
        void Note(string text) => Inspector.Children.Add(new TextBlock {Text=text,Style=(Style)FindResource("Small"),Margin=new(0,8,0,5)});
        void ActionButton(string text,Action action,bool danger=false)
        {
            var button=new Button { Content=text,Margin=new(0,8,0,0) };
            button.SetResourceReference(Control.ForegroundProperty,danger?"Danger":"Blue");
            button.Click+=(_,_)=>action();
            Inspector.Children.Add(button);
        }
        if (b==null) {
            Note("Chọn khối để chỉnh thông số hoặc kéo một khối mới từ thư viện.");
            Note("Kéo vùng trống để di chuyển bảng. Lăn chuột để thu phóng.");
            ActionButton("Vừa khung",FitNodes);
            return;
        }
        Inspector.Children.Add(LabelFor(b,true));
        void Field(string caption,string initial,Action<string> change)
        {
            Note(caption);
            var box=new TextBox {Text=initial,MaxLength=200,Style=(Style)Inspector.FindResource("RoundInput")};
            box.TextChanged+=(_,_)=>{change(box.Text); Draw();};
            Inspector.Children.Add(box);
        }
        if (b.Kind==Operation.Start) {
            Note("Kịch bản chạy từ khối này. Kéo nút Tiếp sang một khối khác để đổi bước đầu tiên.");
            Note("Kéo nền để di chuyển bảng. Lăn chuột để thu phóng.");
        }
        if (b.Kind==Operation.Match) Note("Chạm tâm kết quả mới tìm được. Hãy nối từ nhánh Có của khối Tìm ảnh hoặc Tìm chữ.");
        if (b.Kind==Operation.Script) ActionButton("Mở TypeScript",()=>SelectTab(CodeTab));
        if (b.Kind==Operation.Image) {
            Note("Tên ảnh mẫu");
            var list=new ComboBox { ItemsSource=project.Images.Keys,SelectedItem=b.Value,Height=32 };
            list.SelectionChanged+=(_,_)=>{ if(list.SelectedItem is string key){b.Value=key;Draw();} };
            Inspector.Children.Add(list);
            ActionButton("Quản lý ảnh mẫu",()=>SelectTab(VisionTab));
            Field("Độ khớp tối thiểu (%)",b.Threshold,v=>b.Threshold=v);
        }
        if (b.Kind==Operation.Text) Field("Chữ cần tìm",b.Value,v=>b.Value=v);
        if (b.Kind is Operation.Tap or Operation.Hold or Operation.Swipe) {
            Field("X (%)",b.X,v=>b.X=v);
            Field("Y (%)",b.Y,v=>b.Y=v);
        }
        if (b.Kind==Operation.Swipe) {
            Field("Đến X (%)",b.ToX,v=>b.ToX=v);
            Field("Đến Y (%)",b.ToY,v=>b.ToY=v);
        }
        if (b.Kind is Operation.Wait or Operation.Hold or Operation.Swipe)
            Field("Thời gian (ms)",b.Duration,v=>b.Duration=v);
        if (b.Kind!=Operation.End) {
            Note(b.Branch ? $"Có → {Target(b.Next)}\nKhông → {Target(b.Miss)}" : $"Tiếp → {Target(b.Next)}");
            if (b.Next!=null || b.Miss!=null)
                ActionButton("Ngắt đầu ra",()=>{ b.Next=b.Miss=null; SelectBlock(b); Draw(); });
        }
        if (b.Kind!=Operation.Start)
            ActionButton("Xóa khối",()=>{
                project.Nodes.Remove(b);
                foreach (var n in project.Nodes) {
                    if (n.Next==b.Id) n.Next=null;
                    if (n.Miss==b.Id) n.Miss=null;
                }
                SelectBlock(null); Draw();
            },true);
        static string Target(int? id) => id!=null ? "#"+id : "Dừng";
    }
}
