namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Reports the authorization generation of a device client within its provisioning inventory.</summary>
[PublicAPI]
public interface IScimDeviceGrantRevision
{
    /// <summary>Returns an opaque revision that changes on grant, revoke or pause for the client.</summary>
    Task<string> GetAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    );
}
