using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using OpenCvSharp;
using Tesseract;

namespace Mirra;

internal record Hit(double x, double y, double score);
internal record Reading(string Text, Hit? Match);

internal sealed class AutomationVision : IDisposable
{
    // In a single-file publish Assembly.Location is empty. Tesseract's loader
    // resolves the two native DLLs under x64 relative to this explicit root.
    static AutomationVision() => TesseractEnviornment.CustomSearchPath=AppContext.BaseDirectory;
    TesseractEngine? ocr;
    public void Dispose() => ocr?.Dispose();

    public static Mat Decode(byte[] data)
    {
        var image = Cv2.ImDecode(data, ImreadModes.Color);
        if (!image.Empty() && image.Total() <= 24_000_000) return image;
        image.Dispose();
        throw new InvalidDataException("Ảnh không đọc được hoặc vượt 24 triệu điểm ảnh.");
    }

    public static Hit? Find(Mat screen, byte[] sample, double percent)
    {
        using var template = Decode(sample);
        if (template.Width > screen.Width || template.Height > screen.Height) return null;
        if (!(percent >= 1 && percent <= 100)) throw new ArgumentException("Độ khớp phải từ 1 đến 100.");
        // A flat colour has zero variance and can yield a perfect normalized
        // correlation everywhere. Require a distinctive template instead.
        Cv2.MeanStdDev(template, out _, out var sigma);
        if (Math.Max(sigma.Val0, Math.Max(sigma.Val1, sigma.Val2)) < 3)
            throw new InvalidDataException("Ảnh mẫu quá ít chi tiết. Hãy lấy thêm chữ hoặc đường viền.");
        using var scores = new Mat();
        Cv2.MatchTemplate(screen, template, scores, TemplateMatchModes.CCoeffNormed);
        Cv2.MinMaxLoc(scores, out _, out double max, out _, out OpenCvSharp.Point at);
        double score = Math.Round(100 * max, 3);
        return score >= percent ? new Hit((at.X + template.Width * .5) * 100 / screen.Width,
            (at.Y + template.Height * .5) * 100 / screen.Height, score) : null;
    }

    public Reading Read(Mat screen, string phrase = "")
    {
        ocr ??= new TesseractEngine(Engine.Binary("AutomationData"), "vie+eng", EngineMode.LstmOnly);
        using var gray = new Mat();
        Cv2.CvtColor(screen,gray,ColorConversionCodes.BGR2GRAY);
        if (Cv2.Mean(gray).Val0 < 125) Cv2.BitwiseNot(gray,gray);
        using var pix = Pix.LoadFromMemory(gray.ToBytes(".png"));
        using var page = ocr.Process(pix, PageSegMode.SparseText);
        var text = page.GetText().Trim();
        if (string.IsNullOrWhiteSpace(phrase)) return new(text,null);
        using var it = page.GetIterator();
        it.Begin();
        var line = new StringBuilder();
        var words = new List<(int End, Tesseract.Rect Box)>();
        do {
            if (it.IsAtBeginningOf(PageIteratorLevel.TextLine)) { line.Clear(); words.Clear(); }
            string? word = it.GetText(PageIteratorLevel.Word);
            if (string.IsNullOrWhiteSpace(word) || !it.TryGetBoundingBox(PageIteratorLevel.Word, out var box)) continue;
            if (line.Length != 0) line.Append(' ');
            line.Append(word);
            words.Add((line.Length,box));
            int start = line.ToString().IndexOf(phrase.Trim(),StringComparison.OrdinalIgnoreCase);
            if (start < 0) continue;
            var first = words.First(w => w.End > start).Box;
            return new(text, new Hit((first.X1 + box.X2)*50d/screen.Width,
                (first.Y1 + box.Y2)*50d/screen.Height,it.GetConfidence(PageIteratorLevel.Word)));
        } while (it.Next(PageIteratorLevel.Word));
        return new(text,null);
    }
}

internal interface IAutomationDevice
{
    byte[] Capture(CancellationToken token);
    void Input(string[] args, CancellationToken token);
}

internal sealed class AdbAutomation(string serial) : IAutomationDevice
{
    public byte[] Capture(CancellationToken token) => Send(["exec-out","screencap","-p"],token);
    public void Input(string[] args, CancellationToken token)
    {
        var response = Encoding.UTF8.GetString(Send(["shell","input",..args],token)).Trim();
        if (response.Length > 0) throw new IOException(response);
    }

    byte[] Send(string[] args, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Engine.Launch("adb.exe",["-s",serial,..args]);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(40));
        using var output = new MemoryStream();
        try {
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            process.StandardOutput.BaseStream.CopyToAsync(output,timeout.Token).GetAwaiter().GetResult();
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            string error = errors.GetAwaiter().GetResult().Trim();
            if (process.ExitCode != 0 || error.Contains("SecurityException"))
                throw new IOException(error.Length == 0 ? "Không gửi được lệnh ADB." : error);
            return output.ToArray();
        } catch (OperationCanceledException) when (!token.IsCancellationRequested) {
            throw new TimeoutException("Điện thoại không phản hồi ADB.");
        } finally {
            if (!process.HasExited) process.Kill();
        }
    }
}
