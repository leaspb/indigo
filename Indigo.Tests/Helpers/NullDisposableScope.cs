namespace Indigo.Tests.Helpers;

public sealed class NullDisposableScope : IDisposable
{
    public static readonly NullDisposableScope Instance = new();

    private NullDisposableScope()
    {
    }

    public void Dispose()
    {
    }
}
