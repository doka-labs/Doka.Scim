namespace Doka.Scim;

/// <summary>Derives userName comparison keys without changing the displayed resource value.</summary>
[PublicAPI]
public interface IScimUserNamePreparation
{
    /// <summary>Validates an entire userName and returns its UsernameCaseMapped comparison key.</summary>
    string GetComparisonKey(
        string value
    );

    /// <summary>Transforms a well-formed Unicode substring operand using its own casing context.</summary>
    string GetFragmentComparisonKey(
        string value
    );
}
