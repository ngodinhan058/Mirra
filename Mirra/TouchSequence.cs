using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;

namespace Mirra;

// Numeric values and limits match keymap_sequence.inc. Steps are local touch
// commands; the editor never passes text to a shell or an interpreter.
internal enum StepKind { Wait, Tap, Hold, Swipe }
internal readonly record struct TouchStep(StepKind Kind, int Ms, int X=0, int Y=0, int Ex=0, int Ey=0)
{
    internal const int Limit = 64;
    internal bool Valid => (int)Kind is >= 0 and <= 3 && Ms is >= 1 and <= 30000 &&
        (Kind != StepKind.Tap || Ms == 40) && X is >= 0 and <= 10000 && Y is >= 0 and <= 10000 &&
        Ex is >= 0 and <= 10000 && Ey is >= 0 and <= 10000;
    internal static string Coord(int n) => (n/100m).ToString("0.##",CultureInfo.InvariantCulture);
    internal string Code => Kind switch {
        StepKind.Tap => $"tap {Coord(X)} {Coord(Y)}",
        StepKind.Hold => $"hold {Coord(X)} {Coord(Y)} {Ms}",
        StepKind.Swipe => $"swipe {Coord(X)} {Coord(Y)} {Coord(Ex)} {Coord(Ey)} {Ms}",
        _ => $"wait {Ms}"
    };
    internal string Label => Kind switch {
        StepKind.Tap => "Chạm",
        StepKind.Hold => Ms < 180 ? "Chạm" : "Giữ",
        StepKind.Swipe => "Vuốt",
        _ => "Chờ"
    };

    internal static string? Parse(string text, List<TouchStep> steps)
    {
        steps.Clear();
        int line = 0;
        foreach (string raw in text.Split('\n')) {
            ++line;
            string[] f = raw.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if (f.Length == 0) continue;
            if (steps.Count >= Limit) return $"Tối đa {Limit} bước.";
            int Pos(int i) => decimal.TryParse(f[i],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)
                && n is >= 0 and <= 100 && n*100 == decimal.Truncate(n*100) ? (int)(n*100) : -1;
            int Time(int i) => int.TryParse(f[i],NumberStyles.None,CultureInfo.InvariantCulture,out var n) ? n : 0;
            TouchStep step = (f[0].ToLowerInvariant(),f.Length) switch {
                ("tap",3) => new(StepKind.Tap,40,Pos(1),Pos(2)),
                ("hold",4) => new(StepKind.Hold,Time(3),Pos(1),Pos(2)),
                ("swipe",6) => new(StepKind.Swipe,Time(5),Pos(1),Pos(2),Pos(3),Pos(4)),
                ("wait",2) => new(StepKind.Wait,Time(1)),
                _ => default
            };
            if (!step.Valid) return $"Dòng {line} · Kiểm tra lệnh, tọa độ 0–100 và thời gian 1–30000 ms.";
            steps.Add(step);
        }
        return steps.Any(s => s.Kind != StepKind.Wait) ? null : "Thêm ít nhất một lần chạm, giữ hoặc vuốt.";
    }
}

internal record SequenceRequest(int Token, bool Macro, int Loops, Rect Frame, int Orientation, TouchStep[] Steps)
{
    internal static SequenceRequest? Read(string data)
    {
        string[] fields = data.Split(',');
        if (fields.Length > TouchStep.Limit+1) return null;
        static int[] Numbers(string field) => field.Split(':').Select(s => int.TryParse(s,out int n) ? n : -1).ToArray();
        var h = Numbers(fields[0]);
        if (h.Length != 8 || h[0] is < 1 or > 32767 || h[1] is not (8 or 9) || h[2] is < 1 or > 20 ||
            h[5] <= 0 || h[6] <= 0 || h[7] is < 0 or > 7) return null;
        var steps = new TouchStep[fields.Length-1];
        for (int i=0; i<steps.Length; ++i) {
            var f = Numbers(fields[i+1]);
            if (f.Length != 6) return null;
            steps[i] = new((StepKind)f[0],f[1],f[2],f[3],f[4],f[5]);
            if (!steps[i].Valid) return null;
        }
        return new(h[0],h[1]==8,h[2],new(h[3],h[4],h[5],h[6]),h[7],steps);
    }

    internal bool Submit(Func<GameCommand,int,bool> send, IReadOnlyList<TouchStep> steps, int loops)
    {
        if (steps.Count is < 1 or > TouchStep.Limit || loops is < 1 or > 20 ||
            steps.Any(s => !s.Valid) || steps.All(s => s.Kind == StepKind.Wait) ||
            !send(GameCommand.SequenceStart,Token)) return false;
        foreach (var s in steps) {
            if (!send(GameCommand.SequenceFrom,s.X | (s.Y<<16)) ||
                !send(GameCommand.SequenceTo,s.Ex | (s.Ey<<16)) ||
                !send(GameCommand.SequenceStep,s.Ms | ((int)s.Kind<<16))) return false;
        }
        return send(GameCommand.SequenceApply,(Token<<16) | (loops<<8) | steps.Count);
    }

    // Normalized device -> oriented view. Inverting a reflection gives itself.
    internal Point Transform(Point p, bool inverse=false)
    {
        int o = inverse && Orientation is 1 or 3 ? 4-Orientation : Orientation;
        return o switch {
            1 => new(1-p.Y,p.X), 2 => new(1-p.X,1-p.Y), 3 => new(p.Y,1-p.X),
            4 => new(1-p.X,p.Y), 5 => new(1-p.Y,1-p.X), 6 => new(p.X,1-p.Y),
            7 => new(p.Y,p.X), _ => p
        };
    }
}
