namespace Doka.Scim.Protocol.Admission;

/// <summary>Creates the overload answers of the built-in coordinators.</summary>
internal static class ScimAdmissionRefusals
{
    /// <summary>Returns the answer for occupied capacity; it is the same text for every reason.</summary>
    internal static ScimProtocolException Overloaded(
        ScimAdmissionRefusal refusal
    ) => new(ScimHttpStatusCodes.ServiceUnavailable, null, "The configured SCIM operation capacity is occupied.")
    {
        AdmissionRefusal = refusal,
    };

    /// <summary>Returns the answer for a shared state that other hosts changed on every attempt.</summary>
    internal static ScimProtocolException Contended() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The SCIM operation capacity could not be confirmed.") { AdmissionRefusal = ScimAdmissionRefusal.Contended };
}
