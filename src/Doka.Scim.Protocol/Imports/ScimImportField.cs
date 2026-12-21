namespace Doka.Scim.Protocol.Importing;

/// <summary>
///     Maps one customer field (exact JSON property segments or zero-based array indices) to a declared SCIM
///     attribute.
/// </summary>
[PublicAPI]
public sealed class ScimImportField
{
    /// <summary>Registers a customer path, target and optional typed conversion.</summary>
    public ScimImportField(
        IEnumerable<string> sourcePath,
        ScimFilterPath target,
        Func<JsonElement, JsonElement>? convert = null
    )
    {
        SourcePath = ScimImportPath.Bind(sourcePath, nameof(sourcePath));
        ArgumentNullException.ThrowIfNull(target);
        Target = target;
        Convert = convert;
    }

    /// <summary>Gets the exact customer property path.</summary>
    public ImmutableArray<string> SourcePath { get; }

    /// <summary>Gets the registered SCIM target.</summary>
    public ScimFilterPath Target { get; }

    internal Func<JsonElement, JsonElement>? Convert { get; }
}
