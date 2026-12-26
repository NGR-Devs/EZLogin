using EZLogin.Core.Abstractions;

namespace EZLogin.Core.Interop;

public sealed class SystemSleepProvider : ISleepProvider
{
    public bool Sleep(int milliseconds, CancellationToken cancellationToken)
    {
        if (milliseconds <= 0)
        {
            return !cancellationToken.IsCancellationRequested;
        }

        try
        {
            return !cancellationToken.WaitHandle.WaitOne(milliseconds);
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }
}
