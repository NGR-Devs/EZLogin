using EZLogin.Core.Models;

namespace EZLogin.Core.Abstractions;

public interface IWin32ScreenService
{
    ScreenFrame? CaptureRegion(Rect2D screenBounds);
}
