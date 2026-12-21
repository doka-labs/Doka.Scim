namespace Doka.Scim.Protocol.Resources;

/// <summary>Represents validated POST or PUT input before authorization and application of the write.</summary>
[PublicAPI]
public sealed class ScimResourceInput
{
    private readonly ImmutableArray<ScimWriteOnlyInput> _writeOnly;

    internal ScimResourceInput(
        JsonElement attributes,
        ImmutableArray<ScimWriteOnlyInput> writeOnly
    )
    {
        WritableAttributes = attributes;
        _writeOnly = writeOnly;
    }

    /// <summary>
    ///     Gets submitted writable members, keeping their input presence. This may contain personal data.
    /// </summary>
    [JsonIgnore]
    public JsonElement WritableAttributes { get; }

    /// <summary>Gets whether the request carried a creation password that its client profile ignores.</summary>
    internal bool IgnoredCreationPassword { get; init; }

    /// <summary>
    ///     Returns write-only inputs and writable, never-returned members to the authorized write processor.
    /// </summary>
    public ImmutableArray<ScimWriteOnlyInput> GetWriteOnlyValues() => _writeOnly;
}
