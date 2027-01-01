using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using OpenCvSharp;

namespace Mirra;

[JsonConverter(typeof(JsonStringEnumConverter<Operation>))]
internal enum Operation { Start, Image, Text, Match, Tap, Hold, Swipe, Wait, Script, End }

internal sealed class Block
{
    public int Id { get; set; }
    public Operation Kind { get; set; }
    public double Left { get; set; }
    public double Top { get; set; }
    public int? Next { get; set; }
    public int? Miss { get; set; }
    public string Value { get; set; } = "";
    public string X { get; set; } = "50";
    public string Y { get; set; } = "50";
    public string ToX { get; set; } = "50";
    public string ToY { get; set; } = "25";
    public string Duration { get; set; } = "500";
    public string Threshold { get; set; } = "90";

    [JsonIgnore] public bool Branch => Kind is Operation.Image or Operation.Text;
    [JsonIgnore] public string Name => Kind switch {
        Operation.Start => "Bắt đầu", Operation.Image => "Tìm ảnh", Operation.Text => "Tìm chữ · OCR",
        Operation.Match => "Chạm kết quả", Operation.Tap => "Chạm", Operation.Hold => "Nhấn giữ",
        Operation.Swipe => "Vuốt", Operation.Wait => "Chờ", Operation.Script => "TypeScript", _ => "Kết thúc"
    };
    [JsonIgnore] public string Detail => Kind switch {
        Operation.Tap => $"{X}%, {Y}%", Operation.Hold => $"{X}%, {Y}%  ·  {Duration} ms",
        Operation.Swipe => $"{X}, {Y} → {ToX}, {ToY}", Operation.Wait => $"{Duration} ms",
        Operation.Image => $"{Value}  ·  {Threshold}%", Operation.Text => Value,
        Operation.Match => "Tâm ảnh hoặc chữ", Operation.Script => "Chạy mã ở thẻ bên",
        Operation.Start => "Điểm vào", _ => "Dừng tại đây"
    };

    public static double Number(string value, double min = 0, double max = 100)
    {
        if (!double.TryParse(value.Replace(',','.'),NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out var number) || !(number >= min && number <= max))
            throw new ArgumentException($"Nhập số từ {min} đến {max}.");
        return number;
    }
    public int Milliseconds() => int.TryParse(Duration,out int ms) && ms is >=1 and <=30000
        ? ms : throw new ArgumentException("Thời gian phải từ 1 đến 30.000 ms.");
}

internal sealed class AutomationProject
{
    public List<Block> Nodes { get; set; } = [];
    public Dictionary<string,byte[]> Images { get; set; } = new();
    public string Script { get; set; } = """
        // Chạy thử để đọc chữ trên màn hình.
        const text: string = ocr();
        log(text || "Chưa đọc được chữ");

        // Bỏ dấu // để chạm khi tìm thấy chữ OK.
        // const ok = findText("OK");
        // if (ok) tap(ok.x, ok.y);
        """;
    public static AutomationProject Example() => new() {
        Nodes = [
            new() { Id=1, Kind=Operation.Start, Left=22, Top=38, Next=2 },
            new() { Id=2, Kind=Operation.Text, Value="OK", Left=240, Top=38, Next=3, Miss=4 },
            new() { Id=3, Kind=Operation.End, Left=460, Top=38 },
            new() { Id=4, Kind=Operation.Wait, Left=240, Top=212, Next=3 }
        ]
    };

    public static AutomationProject Load(string path)
    {
        if (new FileInfo(path).Length > 32_000_000) throw new InvalidDataException("Tệp vượt 32 MB.");
        var p = JsonSerializer.Deserialize<AutomationProject>(File.ReadAllBytes(path));
        if (p?.Nodes == null || p.Images == null || p.Script == null || p.Nodes.Count > 200 ||
            p.Nodes.Any(n => n == null || !Enum.IsDefined(n.Kind) || n.Id is <1 or >1000000 ||
                n.Left is < -780 or >4560 || n.Top is < -630 or >3500 ||
                new[]{n.Value,n.X,n.Y,n.ToX,n.ToY,n.Duration,n.Threshold}.Any(v => v == null || v.Length > 200)) ||
            p.Nodes.Count(n => n.Kind == Operation.Start)!=1 ||
            p.Nodes.Select(n => n.Id).Distinct().Count()!=p.Nodes.Count ||
            p.Images.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length>100 || pair.Value == null))
            throw new InvalidDataException("Tệp kịch bản Mirra không hợp lệ.");
        foreach (var image in p.Images.Values) using (AutomationVision.Decode(image)) { }
        return p;
    }

    public void Save(string path)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(this);
        if (data.Length > 32_000_000) throw new InvalidDataException("Tệp vượt 32 MB. Hãy xóa bớt ảnh mẫu.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp,data); File.Move(temp,path,true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void Check()
    {
        var start = Nodes.Single(n => n.Kind == Operation.Start);
        if (start.Next == null) throw new ArgumentException("Hãy nối khối Bắt đầu.");
        var seen = new HashSet<int>();
        var pending = new Stack<int>();
        pending.Push(start.Id);
        while (pending.TryPop(out int id)) {
            if (!seen.Add(id)) continue;
            var b = Nodes.FirstOrDefault(n => n.Id == id) ?? throw new ArgumentException("Đường nối thiếu đích.");
            if (b.Kind == Operation.End) continue;
            try {
                if (b.Kind == Operation.Image) {
                    if (!Images.ContainsKey(b.Value)) throw new ArgumentException("Chọn ảnh mẫu trước khi chạy.");
                    Block.Number(b.Threshold,1);
                }
                if (b.Kind == Operation.Text && string.IsNullOrWhiteSpace(b.Value)) throw new ArgumentException("Nhập chữ cần tìm.");
                if (b.Kind is Operation.Tap or Operation.Hold or Operation.Swipe) { Block.Number(b.X); Block.Number(b.Y); }
                if (b.Kind == Operation.Swipe) { Block.Number(b.ToX); Block.Number(b.ToY); }
                if (b.Kind is Operation.Hold or Operation.Swipe or Operation.Wait) b.Milliseconds();
            } catch (ArgumentException e) { throw new ArgumentException($"#{b.Id} · {b.Name} — {e.Message}"); }
            if (b.Next is int next) pending.Push(next);
            if (b.Branch && b.Miss is int miss) pending.Push(miss);
        }
    }
}

// All steps execute sequentially on a worker. Only the device boundary knows about ADB.
internal sealed partial class AutomationRun(AutomationProject project, IAutomationDevice device,
    CancellationToken token, Action<string> log) : IDisposable
{
    readonly AutomationVision vision = new();
    int width, height, actions;
    public void Dispose() => vision.Dispose();

    Mat Frame()
    {
        token.ThrowIfCancellationRequested();
        var frame = AutomationVision.Decode(device.Capture(token));
        width = frame.Width;
        height = frame.Height;
        return frame;
    }

    Hit? Image(string name, double threshold)
    {
        if (!project.Images.TryGetValue(name,out var bytes)) throw new ArgumentException("Thiếu ảnh mẫu " + name);
        using var frame = Frame();
        return AutomationVision.Find(frame,bytes,threshold);
    }

    Reading Ocr(string phrase)
    {
        using var frame = Frame();
        return vision.Read(frame,phrase);
    }

    static string Pixel(double coordinate, int size)
    {
        if (!(coordinate >= 0 && coordinate <= 100)) throw new ArgumentException("Tọa độ phải từ 0 đến 100%.");
        return Math.Min(size-1,(int)Math.Round(coordinate*size/100)).ToString(CultureInfo.InvariantCulture);
    }

    static int Time(double ms) => ms is >=1 and <=30000 ? (int)ms :
        throw new ArgumentException("Thời gian phải từ 1 đến 30.000 ms.");

    void Gesture(double x, double y, double ex = 0, double ey = 0, int ms = 0)
    {
        token.ThrowIfCancellationRequested();
        if (++actions > 1000) throw new InvalidOperationException("Đạt giới hạn 1.000 thao tác.");
        if (width == 0) Frame().Dispose();
        var a = Pixel(x,width);
        var b = Pixel(y,height);
        device.Input(ms == 0 ? ["tap",a,b] : ["swipe",a,b,Pixel(ex,width),Pixel(ey,height),
            ms.ToString(CultureInfo.InvariantCulture)],token);
    }

    void Wait(double ms)
    {
        if (token.WaitHandle.WaitOne(Time(ms))) token.ThrowIfCancellationRequested();
    }

    internal Action<int>? Started { get; set; }

    public void Blueprint()
    {
        project.Check();
        int? id = project.Nodes.Single(n => n.Kind == Operation.Start).Id;
        Hit? last = null;
        for (int count=0; id != null; count++) {
            token.ThrowIfCancellationRequested();
            if (count >= 1000) throw new InvalidOperationException("Đạt giới hạn 1.000 bước.");
            var b = project.Nodes.Single(n => n.Id == id);
            Started?.Invoke(b.Id);
            log($"#{b.Id}  {b.Name}   {b.Detail}");
            id = b.Next;
            switch (b.Kind) {
                case Operation.End: return;
                case Operation.Image: last = Image(b.Value,Block.Number(b.Threshold,1)); break;
                case Operation.Text: last = Ocr(b.Value).Match; break;
                case Operation.Match:
                    if (last == null) throw new InvalidOperationException("Chưa tìm thấy ảnh hoặc chữ để chạm.");
                    Gesture(last.x,last.y);
                    last = null;
                    break;
                case Operation.Tap: Gesture(Block.Number(b.X),Block.Number(b.Y)); last=null; break;
                case Operation.Hold:
                    double x=Block.Number(b.X), y=Block.Number(b.Y);
                    Gesture(x,y,x,y,b.Milliseconds()); last=null; break;
                case Operation.Swipe:
                    Gesture(Block.Number(b.X),Block.Number(b.Y),Block.Number(b.ToX),Block.Number(b.ToY),b.Milliseconds());
                    last=null; break;
                case Operation.Wait: Wait(b.Milliseconds()); break;
                case Operation.Script: Script(); last=null; break;
            }
            if (b.Branch) {
                if (last == null) { log("Không thấy"); id=b.Miss; }
                else log($"Tìm thấy ở {last.x:0.#}%, {last.y:0.#}%  ·  {last.score:0.#}%");
            }
        }
    }
}
