using OpenCvSharp;
using Tesseract;

namespace VnEinvoice.Desktop;

public sealed record CaptchaOcrResult(string Text, float Confidence);

public interface ICaptchaOcrService
{
    Task<CaptchaOcrResult> RecognizeAsync(byte[] png, CancellationToken ct);
}

public sealed class CaptchaOcrService : ICaptchaOcrService
{
    public Task<CaptchaOcrResult> RecognizeAsync(byte[] png, CancellationToken ct) => Task.Run(() =>
    {
        ct.ThrowIfCancellationRequested();
        if (png.Length is 0 or > 4 * 1024 * 1024) throw new InvalidDataException("Ảnh CAPTCHA không hợp lệ cho OCR.");
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("OCR yêu cầu bản Windows x64.");
        var dataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
        if (!File.Exists(Path.Combine(dataPath, "eng.traineddata")))
            throw new FileNotFoundException("Thiếu dữ liệu OCR. Vui lòng giữ nguyên thư mục tessdata khi giải nén phần mềm.");

        using var input = Cv2.ImDecode(png, ImreadModes.Grayscale);
        if (input.Empty() || input.Width > 2000 || input.Height > 1000)
            throw new InvalidDataException("Kích thước ảnh CAPTCHA không được hỗ trợ.");
        using var enlarged = new Mat();
        Cv2.Resize(input, enlarged, new OpenCvSharp.Size(), 3, 3, InterpolationFlags.Cubic);
        using var binary = new Mat();
        Cv2.Threshold(enlarged, binary, 0, 255, ThresholdTypes.Binary | ThresholdTypes.Otsu);
        using var ink = new Mat();
        Cv2.BitwiseNot(binary, ink);
        using var points = new Mat();
        Cv2.FindNonZero(ink, points);
        if (points.Empty()) return new CaptchaOcrResult("", 0);
        using var cropped = new Mat(binary, Cv2.BoundingRect(points));
        using var bordered = new Mat();
        Cv2.CopyMakeBorder(cropped, bordered, 20, 20, 20, 20, BorderTypes.Constant, Scalar.White);
        ct.ThrowIfCancellationRequested();

        using var engine = new TesseractEngine(dataPath, "eng", EngineMode.LstmOnly);
        engine.SetVariable("tessedit_char_whitelist", "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");
        using var image = Pix.LoadFromMemory(bordered.ToBytes(".png"));
        using var page = engine.Process(image, PageSegMode.SingleWord);
        var text = string.Concat(page.GetText().Where(c => !char.IsWhiteSpace(c)));
        ct.ThrowIfCancellationRequested();
        if (text.Length is < 4 or > 10 || text.Any(c => !char.IsAsciiLetterUpper(c) && !char.IsAsciiDigit(c)))
            return new CaptchaOcrResult("", 0);
        return new CaptchaOcrResult(text, page.GetMeanConfidence());
    }, ct);
}
