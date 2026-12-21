namespace Doka.EntityFrameworkCore.Scim.Specification;

internal static class ScimBusyRepetition
{
    private const int Limit = 8;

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
            catch (ScimProtocolException error) when (IsBusy(error) && repetition < Limit)
            {
                // WHY: The store rolls a serialization loser back and reports it as busy without repeating the unit,
                // so the caller repeats the whole call. Past the limit the last busy error fails the test.
                await Task.Delay(TimeSpan.FromMilliseconds(10 << repetition), cancellationToken);
            }
        }
    }
}
