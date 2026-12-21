namespace Doka.Scim;

internal interface IScimNormalizationData
{
    byte CombiningClass(
        int scalar
    );

    bool Decomposition(
        int scalar,
        [NotNullWhen(true)] out int[]? value
    );

    bool Composition(
        int first,
        int second,
        out int composite
    );
}
