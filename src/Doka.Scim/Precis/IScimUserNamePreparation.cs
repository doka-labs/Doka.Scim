namespace Doka.Scim;

/// <summary>Derives userName comparison keys without changing the displayed resource value.</summary>
[PublicAPI]
public interface IScimUserNamePreparation
{
    /// <summary>
    ///     Validates an entire userName and returns its UsernameCaseMapped comparison key; false when it is invalid.
    /// </summary>
    bool TryGetComparisonKey(
        string value,
        [NotNullWhen(true)] out string? key
    );

    /// <summary>
    ///     Transforms a Unicode substring operand using its own casing context; false when it is not well-formed.
    /// </summary>
    bool TryGetFragmentComparisonKey(
        string value,
        [NotNullWhen(true)] out string? key
    );
}
