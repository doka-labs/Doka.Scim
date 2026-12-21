namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Host-controlled capture, protected retention and handling of access audit delivery failures.</summary>
[PublicAPI]
public interface IScimAccessAudit
{
    /// <summary>Consumes the actual observed outcome independently of the resource mutation journal.</summary>
    Task RecordAsync(
        ScimAccessObservation observation,
        CancellationToken cancellationToken
    );
}
