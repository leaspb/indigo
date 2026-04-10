namespace Indigo.Tests;

internal static class TestHelpers
{
    /// <summary>
    /// Polls a predicate at a fixed interval until it returns true or the timeout elapses.
    /// </summary>
    public static async Task PollUntilAsync(
        Func<bool> predicate,
        TimeSpan timeout,
        TimeSpan? pollInterval = null)
    {
        var interval = pollInterval ?? TimeSpan.FromMilliseconds(25);
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(interval);
        }

        throw new TimeoutException($"Predicate did not become true within {timeout}.");
    }
}
