using EZLogin.Core.Abstractions;
using EZLogin.Core.Models;
using EZLogin.Core.Services;

namespace EZLogin.Core.Tests;

public sealed class OrangeErrorDetectorTests
{
    private sealed class StubOcrService : ITextOcrService
    {
        private readonly string? _text;

        public StubOcrService(string? text, bool isAvailable = true)
        {
            _text = text;
            IsAvailable = isAvailable;
        }

        public bool IsAvailable { get; }

        public string? RecognizeText(ScreenFrame? frame, int timeoutMs = 250) => _text;
    }

    [Fact]
    public void DetectVisual_GreenStatusText_ReturnsNotDetected()
    {
        ScreenFrame frame = SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, includeGreenText: true);

        OrangeErrorResult result = OrangeErrorDetector.DetectVisual(frame);

        Assert.False(result.Detected);
    }

    [Fact]
    public void DetectVisual_OrangePixelsAboveDividerOnly_ReturnsNotDetected()
    {
        ScreenFrame frame = SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, includeOrangeAboveDivider: true);

        OrangeErrorResult result = OrangeErrorDetector.DetectVisual(frame);

        Assert.False(result.Detected);
    }

    [Fact]
    public void DetectVisual_OrangeErrorInBlackBar_DetectsWithStableHash()
    {
        ScreenFrame frame1 = SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, includeOrangeError: true);
        ScreenFrame frame2 = SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, includeOrangeError: true);

        OrangeErrorResult res1 = OrangeErrorDetector.DetectVisual(frame1);
        OrangeErrorResult res2 = OrangeErrorDetector.DetectVisual(frame2);

        Assert.True(res1.Detected);
        Assert.True(res1.DarkMarginRatio >= 0.80);
        Assert.NotEmpty(res1.SignatureHash);
        Assert.Equal(res1.SignatureHash, res2.SignatureHash);
    }

    [Fact]
    public void DetectWithOcr_PasswordEntryHasFailed_DetectedEvenWithoutOrangePixels()
    {
        ScreenFrame frame = SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720);
        var ocr = new StubOcrService("Password entry has failed 3 out of 1 times.");

        OrangeErrorResult result = OrangeErrorDetector.DetectWithOcr(frame, ocr, forceOcr: true);

        Assert.True(result.Detected);
        Assert.Contains("Password entry has failed", result.RecognizedText);
    }

    [Fact]
    public void DetectWithOcr_FileIntegrityCheckComplete_IsIgnored()
    {
        ScreenFrame frame = SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720);
        var ocr = new StubOcrService("File integrity check complete.");

        OrangeErrorResult result = OrangeErrorDetector.DetectWithOcr(frame, ocr, forceOcr: true);

        Assert.False(result.Detected);
    }
}
