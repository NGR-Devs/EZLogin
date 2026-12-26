namespace EZLogin.Core.Models;

public sealed record OrangeErrorResult(
    bool Detected,
    int PixelCount,
    Rect2D BoundingBox,
    double DarkMarginRatio,
    string SignatureHash,
    string? RecognizedText,
    string Reason)
{
    public static OrangeErrorResult None { get; } = new(false, 0, default, 0.0, string.Empty, null, string.Empty);
}
