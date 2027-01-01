using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Mirra;

internal partial class AutomationStudio
{
    bool autoFit=true;
    Point? panFrom;
    Vector panOffset;

    void ResizeBoard(object sender,SizeChangedEventArgs e)
    {
        if (autoFit && Viewport.ActualWidth>0) FitNodes();
    }

    GridLength logSize;
    void TogglePanels(object sender,RoutedEventArgs e)
    {
        bool show=LibraryColumn.Width.Value==0;
        LibraryColumn.Width=new GridLength(show ? 184 : 0);
        DetailsColumn.Width=new GridLength(show ? 230 : 0);
        if (!show) logSize=LogRow.Height;
        LogRow.MinHeight=show ? 80 : 0;
        LogRow.Height=show ? logSize : new GridLength(0);
        DividerRow.Height=new GridLength(show ? 6 : 0);
        FocusButton.ToolTip=show ? "Ẩn hai bảng bên · F4" : "Hiện hai bảng bên · F4";
        FocusButton.Tag=show ? null : "selected";
        autoFit=true;
    }

    void FitAll(object sender,RoutedEventArgs e) => FitNodes();
    void FitNodes()
    {
        autoFit=true;
        if (Viewport.ActualWidth<1 || Viewport.ActualHeight<1) return;
        double x=project.Nodes.Min(b=>b.Left), y=project.Nodes.Min(b=>b.Top);
        double w=project.Nodes.Max(b=>b.Left)+CardWidth-x;
        double h=project.Nodes.Max(b=>b.Top)+CardHeight-y;
        double ratio=Math.Min(1.12,Math.Min((Viewport.ActualWidth-50)/w,(Viewport.ActualHeight-94)/h));
        SetScale(ratio,new Point(x+w*.5,y+h*.5),new Point(Viewport.ActualWidth/2,Viewport.ActualHeight/2-20));
    }

    void SetScale(double scale,Point content,Point anchor)
    {
        scale=Math.Clamp(scale,.08,2);
        Zoom.ScaleX=Zoom.ScaleY=scale;
        ScaleLabel.Content=$"{scale:P0}";
        Viewport.ScrollToHorizontalOffset((800+content.X)*scale-anchor.X);
        Viewport.ScrollToVerticalOffset((650+content.Y)*scale-anchor.Y);
    }
    void Magnify(double factor, Point? position=null)
    {
        autoFit=false;
        var p=position ?? new Point(Viewport.ActualWidth/2,Viewport.ActualHeight/2);
        SetScale(Zoom.ScaleX*factor,Viewport.TranslatePoint(p,Board),p);
    }
    void ZoomIn(object sender,RoutedEventArgs e) => Magnify(1.16);
    void ZoomOut(object sender,RoutedEventArgs e) => Magnify(1/1.16);
    void OriginalSize(object sender,RoutedEventArgs e) => Magnify(1/Zoom.ScaleX);
    void Wheel(object sender,MouseWheelEventArgs e)
    {
        Magnify(e.Delta>0 ? 1.12 : 1/1.12,e.GetPosition(Viewport));
        e.Handled=true;
    }
    void Pan(object sender,MouseEventArgs e)
    {
        if (!Viewport.IsMouseCaptured || panFrom is not Point start) return;
        var movement=e.GetPosition(Viewport)-start;
        autoFit=false;
        Viewport.ScrollToHorizontalOffset(panOffset.X-movement.X);
        Viewport.ScrollToVerticalOffset(panOffset.Y-movement.Y);
    }
    void EndPan(object sender,MouseButtonEventArgs e)
    {
        if (panFrom==null) return;
        panFrom=null;
        Viewport.ReleaseMouseCapture();
        Viewport.Cursor=null;
    }

    void BuildSnippets()
    {
        foreach (var margin in Code.TextArea.LeftMargins.OfType<FrameworkElement>()) margin.Margin=new Thickness(0,0,8,0);
        Code.Options.ConvertTabsToSpaces=true;
        Code.Options.HighlightCurrentLine=true;
        Code.TextArea.TextView.CurrentLineBackground=new SolidColorBrush(Color.FromRgb(30,43,70));
        Code.TextArea.TextView.CurrentLineBorder=null;
        Code.TextArea.Caret.CaretBrush=Brushes.Aquamarine;
        Code.TextArea.TextView.LineTransformers.Add(new ScriptColors());
        void PositionChanged() => Position.Text=$"Dòng {Code.TextArea.Caret.Line}    Cột {Code.TextArea.Caret.Column}      ·      TypeScript";
        Code.TextArea.Caret.PositionChanged+=(_,_)=>PositionChanged();
        PositionChanged();
        void Add(string label, string snippet)
        {
            var button=new Button { Content=label, FontFamily=new FontFamily("Cascadia Mono, Consolas"),
                HorizontalContentAlignment=HorizontalAlignment.Left, Height=32, FontSize=13, ToolTip=snippet };
            button.SetResourceReference(ForegroundProperty,"Blue");
            button.Click+=(_,_)=>{
                var start=Code.SelectionStart;
                var insert=snippet+Environment.NewLine;
                Code.SelectedText=insert;
                Code.CaretOffset=Math.Min(Code.Text.Length,start+insert.Length);
                Code.Focus();
                Code.ScrollToLine(Code.TextArea.Caret.Line);
            };
            Snippets.Children.Add(button);
        }
        Add("tap(x, y)","tap(50, 50);");
        Add("hold(x, y, ms)","hold(50, 50, 500);");
        Add("swipe(x, y, x2, y2, ms)","swipe(50, 75, 50, 25, 300);");
        Add("wait(ms)","wait(500);");
        Add("log(message)","log(\"Đã chạy\");");
        Add("ocr()","log(ocr());");
        Add("findText(\"Đồng ý\")","{ const result = findText(\"Đồng ý\"); if (result) log(JSON.stringify(result)); }");
        Add("findImage(\"nut\", 90)","{ const result = findImage(\"nut\", 90); if (result) log(JSON.stringify(result)); }");
    }

    static (string icon,string foreground,string background) Appearance(Operation kind) => kind switch {
        Operation.Start => ("\uE768","StatusText","StatusSurface"),
        Operation.End => ("\uE71A","Danger","DangerSurface"),
        Operation.Image => ("\uEB9F","StatusText","StatusSurface"),
        Operation.Text => ("\uE8D2","StatusText","StatusSurface"),
        Operation.Wait => ("\uE823","Caution","CautionSurface"),
        Operation.Script => ("\uE943","Caution","CautionSurface"),
        Operation.Swipe => ("\uE7C2","Blue","EditBackground"),
        Operation.Match => ("\uE81D","Blue","EditBackground"),
        Operation.Hold => ("\uE7C9","Blue","EditBackground"),
        _ => ("\uE815","Blue","EditBackground")
    };

    FrameworkElement LabelFor(Block block,bool number=false)
    {
        var (icon,fg,bg)=Appearance(block.Kind);
        var row=new DockPanel { LastChildFill=true };
        var glyph=new TextBlock { Text=icon,FontFamily=new("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize=15,
            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
        glyph.SetResourceReference(TextBlock.ForegroundProperty,fg);
        var badge=new Border { Width=27,Height=27,CornerRadius=new(8),Child=glyph,Margin=new(0,0,8,0) };
        badge.SetResourceReference(Border.BackgroundProperty,bg);
        row.Children.Add(badge);
        if (number) {
            var id=new TextBlock {Text="#"+block.Id,FontSize=11,VerticalAlignment=VerticalAlignment.Center,Margin=new(2,0,0,0)};
            id.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            DockPanel.SetDock(id,Dock.Right);
            row.Children.Add(id);
        }
        var label=new TextBlock { Text=block.Name,FontSize=13,FontWeight=FontWeights.SemiBold,
            VerticalAlignment=VerticalAlignment.Center, TextTrimming=TextTrimming.CharacterEllipsis };
        label.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        row.Children.Add(label);
        return row;
    }
}
