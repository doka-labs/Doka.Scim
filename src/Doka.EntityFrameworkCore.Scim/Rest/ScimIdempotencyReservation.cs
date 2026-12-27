namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity used by host-generated EF compiled models for persisted idempotency keys.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimIdempotencyReservation
{
    internal ScimIdempotencyReservation() { }

    internal string StorageKey { get; private set; } = string.Empty;
    internal string Claim { get; private set; } = string.Empty;
    internal long ExpiresUtcTicks { get; private set; }
    internal byte[] Fingerprint { get; private set; } = [];
    internal int? Status { get; private set; }
    internal string? ResourceId { get; private set; }
    internal string? ProblemCode { get; private set; }
}
