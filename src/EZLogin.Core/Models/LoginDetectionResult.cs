namespace EZLogin.Core.Models;

public sealed record LoginDetectionResult(
    bool IsDetected,
    Rect2D IdFieldRect,
    Rect2D PasswordFieldRect,
    double Score)
{
    public static LoginDetectionResult NotDetected { get; } = new(false, default, default, 0.0);

    public Point2D IdClickPoint => IdFieldRect.Center;

    public Point2D PasswordClickPoint => PasswordFieldRect.Center;

    public Point2D ConnectButtonClickPoint => new(
        IdFieldRect.Left - (int)Math.Round(IdFieldRect.Width * 0.12),
        PasswordFieldRect.Bottom + (int)Math.Round(IdFieldRect.Height * 3.15));

    public Rect2D FieldsUnion => Rect2D.Union(IdFieldRect, PasswordFieldRect);
}
