using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Data Protection of a host whose key ring can be lost, as after a restart without persisted keys.</summary>
internal sealed class ScimReplaceableKeyRing : IDataProtectionProvider
{
    private EphemeralDataProtectionProvider _keys = new();

    public IDataProtector CreateProtector(
        string purpose
    ) => Volatile
        .Read(ref _keys)
        .CreateProtector(purpose);

    /// <summary>Replaces every key, so nothing protected before can be authenticated any more.</summary>
    internal void Replace() => Volatile.Write(ref _keys, new EphemeralDataProtectionProvider());
}
