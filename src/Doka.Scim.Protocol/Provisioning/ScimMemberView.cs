namespace Doka.Scim.Protocol.Provisioning;

/// <summary>How a projection treats the members of a mirroring caller's agreement.</summary>
/// <param name="Carriers">The recorded carriers of the resources in the response.</param>
/// <param name="Unmirrored">Whether the projection serves only a tag or a confirmation digest.</param>
internal readonly record struct ScimMemberView(
    ScimMemberCarriers? Carriers,
    bool Unmirrored
)
{
    /// <summary>
    ///     Gets the view of a projection that yields only an entity tag or a confirmation digest.
    /// </summary>
    /// <remarks>
    ///     WHY: The tag of a mirrored representation depends on the agreement through the variant, not on the
    ///     members it shows, and both sides of a confirmation digest the same unmirrored document.
    /// </remarks>
    internal static ScimMemberView TagOnly { get; } = new(null, true);

    /// <summary>Gets the view of a response, which shows the members a mirroring agreement covers.</summary>
    internal static ScimMemberView Response(
        ScimMemberCarriers? carriers
    ) => new(carriers, false);
}
