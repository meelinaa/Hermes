namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// Waits for something that happens in the background, e.g. in the worker.
/// </summary>
internal static class Poll
{
    /// <summary>Waits until the condition is met. After the timeout, the test fails with the description.</summary>
    /// <param name="condition">Checks whether it has happened.</param>
    /// <param name="timeout">The longest wait.</param>
    /// <param name="describeFailure">Describes what did not happen, e.g. with errors of the worker.</param>
    public static async Task UntilAsync(Func<Task<bool>> condition, TimeSpan timeout, Func<string> describeFailure)
    {
        using CancellationTokenSource deadline = new(timeout);
        while (!await condition())
        {
            if (deadline.IsCancellationRequested)
                Assert.Fail(describeFailure());

            await Task.Delay(100);
        }
    }

    /// <summary>Waits until the condition is met. After the timeout, the test fails with the description.</summary>
    /// <param name="condition">Checks whether it has happened.</param>
    /// <param name="timeout">The longest wait.</param>
    /// <param name="describeFailure">Describes what did not happen.</param>
    public static Task UntilAsync(Func<bool> condition, TimeSpan timeout, Func<string> describeFailure) =>
        UntilAsync(() => Task.FromResult(condition()), timeout, describeFailure);
}
