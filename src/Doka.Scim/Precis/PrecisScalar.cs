namespace Doka.Scim;

internal readonly record struct PrecisScalar(
    byte Disposition,
    byte CombiningClass,
    string Bidi,
    char Joining,
    string Script,
    bool Cased,
    bool CaseIgnorable,
    byte FreeformDisposition,
    bool IsSpace
);
