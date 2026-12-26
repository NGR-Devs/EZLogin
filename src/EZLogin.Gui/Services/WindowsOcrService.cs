using System.Runtime.InteropServices.WindowsRuntime;
using EZLogin.Core.Abstractions;
using EZLogin.Core.Models;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace EZLogin.Gui.Services;

/// <summary>
/// Native Windows 10/11 WinRT wrapper for <see cref="OcrEngine"/>.
/// </summary>
public sealed class WindowsOcrService : ITextOcrService
{
    private readonly OcrEngine? _engine;

    public WindowsOcrService()
    {
        try
        {
            _engine = OcrEngine.TryCreateFromUserProfileLanguages()
                ?? (OcrEngine.AvailableRecognizerLanguages.Count > 0
                    ? OcrEngine.TryCreateFromLanguage(OcrEngine.AvailableRecognizerLanguages[0])
                    : null);
        }
        catch
        {
            _engine = null;
        }
    }

    public bool IsAvailable => _engine is not null;

    public string LanguageTag => _engine?.RecognizerLanguage?.LanguageTag ?? "none";

    public async Task<string?> RecognizeTextAsync(ScreenFrame? frame)
    {
        if (_engine is null
            || frame is null
            || frame.Width <= 0
            || frame.Height <= 0
            || frame.BgraPixels.Length < frame.Width * frame.Height * 4)
        {
            return null;
        }

        try
        {
            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
                frame.BgraPixels.AsBuffer(),
                BitmapPixelFormat.Bgra8,
                frame.Width,
                frame.Height,
                BitmapAlphaMode.Ignore);

            OcrResult result = await _engine.RecognizeAsync(bitmap).AsTask().ConfigureAwait(false);
            string text = result.Text?.Trim() ?? string.Empty;
            return text.Length == 0 ? null : text;
        }
        catch
        {
            return null;
        }
    }

    public string? RecognizeText(ScreenFrame? frame, int timeoutMs = 250)
    {
        if (_engine is null || frame is null)
        {
            return null;
        }

        try
        {
            Task<string?> task = RecognizeTextAsync(frame);
            return task.Wait(timeoutMs) ? task.Result : null;
        }
        catch
        {
            return null;
        }
    }
}
