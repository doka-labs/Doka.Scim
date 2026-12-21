namespace Doka.Scim.Protocol.Search;

/// <summary>Atomic storage of temporal budget and queue partitions selected by a trusted coordinator.</summary>
[PublicAPI]
public interface IScimSearchRateStorage
{
    /// <summary>
    ///     Locks the named partitions, runs the exchange on their current state, and commits all replacements together.
    ///     A
    ///     null value removes the associated state.
    /// </summary>
    Task<T> ExchangeAsync<T>(
        IReadOnlyList<string> partitions,
        Func<IDictionary<string, string?>, T> exchange,
        CancellationToken cancellationToken
    );
}
