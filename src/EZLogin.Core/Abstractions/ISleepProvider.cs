namespace EZLogin.Core.Abstractions;

public interface ISleepProvider
{
    bool Sleep(int milliseconds, CancellationToken cancellationToken);
}
