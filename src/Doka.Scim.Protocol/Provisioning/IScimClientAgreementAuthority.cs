namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Links an authenticated principal to its stable client identity and records the use of the duplicate and member
///     agreements qualified for that client.
/// </summary>
[PublicAPI]
public interface IScimClientAgreementAuthority
{
    /// <summary>
    ///     Resolves the trusted client in this authorized tenant and source. Return null to retain strict input.
    /// </summary>
    string? IdentifyClient(
        ClaimsPrincipal caller,
        string tenantId,
        string sourceId
    );

    /// <summary>
    ///     Records rule version, context and the number of collapsed members before the effective request can be used.
    /// </summary>
    void RecordUse(
        ScimDuplicateAgreement agreement,
        int removedMembers
    );

    /// <summary>
    ///     Records rule version, context and the number of members mapped to their agreed attributes before the
    ///     effective request can be used.
    /// </summary>
    void RecordUse(
        ScimMemberAgreement agreement,
        int mappedMembers
    );
}
