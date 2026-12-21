namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity used by host-generated EF compiled models for persisted cursor references.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimCursorReference
{
    internal ScimCursorReference() { }

    internal string StorageKey { get; private set; } = string.Empty;
    internal long ExpiresUtcTicks { get; private set; }
    internal byte[] ProtectedState { get; private set; } = [];
}
