namespace Doka.EntityFrameworkCore.Scim;

/// <summary>An authorized application account and its current SCIM ownership and override policy.</summary>
[PublicAPI]
public sealed record ScimProfileTarget<TTarget>(
    TTarget Account,
    Func<string, bool> CanApply
)
    where TTarget : class;
