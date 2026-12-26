namespace Doka.EntityFrameworkCore.Scim.Specification;

internal static class ScimBusyRepetition
{
    internal static bool IsBusy(
        ScimProtocolException error
    ) => error is { Status: 503, ScimType: null };

    internal static async Task<TResult> RunAsync<TResult>(
        Func<Task<TResult>> call,
        CancellationToken cancellationToken
    )
    {
        for (var repetition = 0;; repetition++)
        {
            try
            {
                return await call();
            }
            catch (ScimProtocolException error) when (IsBusy(error))
            {
                // WHY: The store rolls a serialization loser back and reports it as busy without repeating the unit,
                // so the caller repeats the whole call. How often a call loses depends on the machine, so the number of
                // repetitions has no limit.
                await Task.Delay(TimeSpan.FromMilliseconds(10 << Math.Min(repetition, 8)), cancellationToken);
            }
        }
    }
}
