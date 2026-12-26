using EZLogin.Core.Models;

namespace EZLogin.Core.Abstractions;

public interface ITextOcrService
{
    bool IsAvailable { get; }

    string? RecognizeText(ScreenFrame? frame, int timeoutMs = 250);
}
