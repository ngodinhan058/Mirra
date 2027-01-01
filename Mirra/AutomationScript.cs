using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using Jint;

namespace Mirra;

internal sealed partial class AutomationRun
{
    string? compiled;
    internal static string Compile(string source, CancellationToken cancel)
    {
        if (source.Length > 100000) throw new ArgumentException("Mã vượt 100.000 ký tự.");
        var start = new ProcessStartInfo(Mirra.Engine.Binary("AutomationData/esbuild.exe")) {
            CreateNoWindow=true, UseShellExecute=false, RedirectStandardInput=true, RedirectStandardOutput=true,
            RedirectStandardError=true, StandardInputEncoding=new UTF8Encoding(false),
            StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8,
            Arguments="--loader=ts --target=es2020 --sourcefile=Mirra.ts --color=false"
        };
        using var process = Process.Start(start) ?? throw new IOException("Không mở được esbuild.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(10000);
        try {
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            process.StandardInput.WriteAsync(source.AsMemory(),timeout.Token).GetAwaiter().GetResult();
            process.StandardInput.Close();
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            if (process.ExitCode != 0) throw new ArgumentException(errors.GetAwaiter().GetResult().Trim());
            return output.GetAwaiter().GetResult();
        } finally {
            if (!process.HasExited) process.Kill();
        }
    }

    public void Script()
    {
        token.ThrowIfCancellationRequested();
        compiled ??= Compile(project.Script,token);
        // Pass primitives only. No CLR interop, module loader, filesystem or shell API.
        using var js = new Jint.Engine(o => o.CancellationToken(token).LimitRecursion(64)
            .MaxStatements(250000).LimitMemory(64_000_000).RegexTimeoutInterval(TimeSpan.FromMilliseconds(500)));
        int messages = 0;
        js.SetValue("log",(Action<string>)(s => {
            if (++messages > 500) throw new InvalidOperationException("Quá 500 dòng nhật ký.");
            log(s.Length > 2000 ? s[..2000] : s);
        }));
        js.SetValue("tap",(Action<double,double>)((x,y) => Gesture(x,y)));
        js.SetValue("hold",(Action<double,double,double>)((x,y,ms) => Gesture(x,y,x,y,Time(ms))));
        js.SetValue("swipe",(Action<double,double,double,double,double>)((x,y,u,v,ms) => Gesture(x,y,u,v,Time(ms))));
        js.SetValue("wait",(Action<double>)Wait);
        js.SetValue("ocr",(Func<string>)(() => Ocr("").Text));
        js.SetValue("_image",(Func<string,double,string>)((name,score) => JsonSerializer.Serialize(Image(name,score))));
        js.SetValue("_text",(Func<string,string>)(value => JsonSerializer.Serialize(Ocr(value).Match)));
        js.Execute("""
            function findImage(name, threshold = 90) { return JSON.parse(_image(name, threshold)); }
            function findText(text) { return JSON.parse(_text(text)); }
            """);
        js.Execute(compiled, "Mirra.js");
    }
}
