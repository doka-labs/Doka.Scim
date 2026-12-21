namespace Doka.Scim.Protocol.Resources;

/// <summary>A supplied private member, scoped to its exact position in the submitted resource.</summary>
[PublicAPI]
public sealed class ScimWriteOnlyInput
{
    private readonly JsonElement _value;

    internal ScimWriteOnlyInput(
        string pointer,
        JsonElement value,
        bool addsValue = false,
        bool mergedPrivateObject = false,
        int?[]? retainedListOwners = null
    )
    {
        Path = pointer;
        _value = value;
        AddsValue = addsValue;
        MergedPrivateObject = mergedPrivateObject;
        RetainedListOwners = retainedListOwners;
    }

    /// <summary>Gets the JSON Pointer identifying the member in canonical SCIM naming.</summary>
    public string Path { get; }

    /// <summary>
    ///     Whether this assignment adds distinct elements to the current protected list, in operation order.
    /// </summary>
    public bool AppendsElements => AddsValue && _value.ValueKind == JsonValueKind.Array;

    internal bool AddsValue { get; }

    internal bool MergedPrivateObject { get; }

    internal int?[]? RetainedListOwners { get; }

    /// <summary>Retrieves the submitted value for protected credential processing.</summary>
    public JsonElement GetValue() => _value;
}
