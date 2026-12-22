namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     Maps one customer field (exact JSON property segments or zero-based array indices) to a declared SCIM
///     attribute.
/// </summary>
[PublicAPI]
public sealed class ScimImportField
{
    /// <summary>Registers a customer path, target and optional typed conversions.</summary>
    /// <param name="sourcePath">The customer path, as exact property segments or zero-based array indices.</param>
    /// <param name="target">The SCIM attribute the field writes.</param>
    /// <param name="convert">Converts a customer value to the SCIM value; null takes the value as it is.</param>
    /// <param name="convertBack">
    ///     Converts a stored SCIM value back to the customer value for a record a REST channel returns. A field with
    /// <paramref name="convert" /> but without it is absent from returned records. A result of JSON null leaves
    ///     the field out.
    /// </param>
    public ScimImportField(
        IEnumerable<string> sourcePath,
        ScimFilterPath target,
        Func<JsonElement, JsonElement>? convert = null,
        Func<JsonElement, JsonElement>? convertBack = null
    )
    {
        SourcePath = ScimImportPath.Bind(sourcePath, nameof(sourcePath));
        ArgumentNullException.ThrowIfNull(target);
        Target = target;
        Convert = convert;
        ConvertBack = convertBack;
    }

    /// <summary>Gets the exact customer property path.</summary>
    public ImmutableArray<string> SourcePath { get; }

    /// <summary>Gets the registered SCIM target.</summary>
    public ScimFilterPath Target { get; }

    internal Func<JsonElement, JsonElement>? Convert { get; }

    internal Func<JsonElement, JsonElement>? ConvertBack { get; }
}
