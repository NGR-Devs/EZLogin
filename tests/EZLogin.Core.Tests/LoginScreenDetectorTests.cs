using EZLogin.Core.Models;
using EZLogin.Core.Services;

namespace EZLogin.Core.Tests;

public sealed class LoginScreenDetectorTests
{
    [Theory]
    [InlineData(1024, 768)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    public void Detect_EmptyLoginFields_FindsBothBoxes(int width, int height)
    {
        ScreenFrame frame = SyntheticFrameBuilder.CreateSyntheticLoginFrame(width, height, originX: 120, originY: 40);

        LoginDetectionResult result = LoginScreenDetector.Detect(frame);

        Assert.True(result.IsDetected);
        Assert.True(result.PasswordFieldRect.Top > result.IdFieldRect.Bottom);
        Assert.InRange(result.IdClickPoint.X, 120 + (int)(width * 0.48), 120 + (int)(width * 0.57));
        Assert.InRange(result.PasswordClickPoint.Y, 40 + (int)(height * 0.54), 40 + (int)(height * 0.62));
    }

    [Fact]
    public void Detect_FilledLoginFields_StillFindsBothBoxes()
    {
        ScreenFrame frame = SyntheticFrameBuilder.CreateSyntheticLoginFrame(1280, 720, includeFilledText: true);

        LoginDetectionResult result = LoginScreenDetector.Detect(frame);

        Assert.True(result.IsDetected);
        Assert.True(result.Score > 4.0);
    }

    [Fact]
    public void Detect_PlainSceneWithoutLoginBox_ReturnsNotDetected()
    {
        ScreenFrame frame = SyntheticFrameBuilder.CreateFilled(1280, 720, 140, 120, 90);

        LoginDetectionResult result = LoginScreenDetector.Detect(frame);

        Assert.False(result.IsDetected);
    }

    [Fact]
    public void Detect_BlackFrame_ReturnsNotDetected()
    {
        ScreenFrame frame = SyntheticFrameBuilder.CreateFilled(1280, 720, 0, 0, 0);

        LoginDetectionResult result = LoginScreenDetector.Detect(frame);

        Assert.False(result.IsDetected);
    }
}
