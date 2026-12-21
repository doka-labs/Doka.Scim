namespace Doka.Scim.Protocol.Patch;

/// <summary>A target and its detached incoming value. JSON null remains distinct from an absent value.</summary>
[PublicAPI]
public sealed class ScimPatchAssignment
{
    internal ScimPatchAssignment(
        ScimPatchPath path,
        JsonElement value,
        bool declaresPairingObject = false
    )
    {
        Path = path;
        Value = value;
        DeclaresPairingObject = declaresPairingObject;
    }

    internal bool DeclaresPairingObject { get; }

    /// <summary>Gets the resolved destination.</summary>
    public ScimPatchPath Path { get; }

    /// <summary>Gets the supplied value. Its kind is Undefined for removals.</summary>
    [JsonIgnore]
    public JsonElement Value { get; }
}
