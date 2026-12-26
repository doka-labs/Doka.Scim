using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;

/// <summary>Stands for the retained key ring of a host; every instance is a ring of its own.</summary>
/// <remarks>WHY: The provider refuses an ephemeral ring for stored values, and a test needs no key files.</remarks>
internal sealed class ScimRetainedKeyRing : IDataProtectionProvider
{
    private readonly EphemeralDataProtectionProvider _keys = new();

    public IDataProtector CreateProtector(
        string purpose
    ) => _keys.CreateProtector(purpose);
}
