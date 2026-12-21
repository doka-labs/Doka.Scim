namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Checks an authorized current representation inside its write concurrency boundary.</summary>
[PublicAPI]
public delegate void ScimWriteGuard(
    ScimResourceSnapshot current
);
