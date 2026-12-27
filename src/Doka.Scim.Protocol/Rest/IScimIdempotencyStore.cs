namespace Doka.Scim.Protocol.Rest;

/// <summary>
///     Durable reservations of idempotency keys with the fingerprint of the first request and the receipt of its
///     answer.
/// </summary>
/// <remarks>
///     Each call commits on its own, independently of pending host changes. Keys arrive already scoped to the
///     tenant, source, client and channel. A reservation removes only a bounded number of expired keys. An expired key
///     can be reserved again while the request that held it still runs. The claim therefore names one reservation, and
///     a store must compare it together with the key in the statement that completes or releases the reservation.
/// </remarks>
[PublicAPI]
public interface IScimIdempotencyStore
{
    /// <summary>
    ///     Reserves an unseen or expired key for a request with the given fingerprint, or returns the entry that
    ///     already holds the key.
    /// </summary>
    /// <param name="key">The scoped storage key.</param>
    /// <param name="claim">The identifier of this reservation, which no other reservation carries.</param>
    /// <param name="fingerprint">The fingerprint of the request.</param>
    /// <param name="expiresAt">The time after which the key counts as unseen.</param>
    /// <param name="cancellationToken">Cancels the reservation.</param>
    /// <returns>Null when this call reserved the key; otherwise the entry that holds it.</returns>
    Task<ScimIdempotencyEntry?> ReserveAsync(
        string key,
        Guid claim,
        byte[] fingerprint,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    );

    /// <summary>Stores the receipt of the request that reserved the key, if its reservation still stands.</summary>
    /// <returns>
    ///     True when the reservation holds the receipt, also when an earlier call stored the same one. False when no
    ///     open reservation carries the claim, for example because the key expired and another request reserved it. The
    ///     store then changes nothing.
    /// </returns>
    Task<bool> CompleteAsync(
        string key,
        Guid claim,
        ScimIdempotencyReceipt receipt,
        CancellationToken cancellationToken
    );

    /// <summary>Releases a reservation that has no receipt, so that a retry runs again.</summary>
    /// <returns>False when no open reservation carries the claim. The store then changes nothing.</returns>
    Task<bool> ReleaseAsync(
        string key,
        Guid claim,
        CancellationToken cancellationToken
    );
}
