namespace Doka.Scim;

internal readonly record struct ScimCollationElement(
    ushort Primary,
    ushort Secondary,
    ushort Tertiary
);
