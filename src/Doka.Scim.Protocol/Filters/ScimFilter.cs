namespace Doka.Scim.Protocol.Filters;

/// <summary>A parsed filter. Attribute binding and value comparisons use the selected resource schema.</summary>
[PublicAPI]
public abstract class ScimFilter
{
    private protected ScimFilter() { }
}
