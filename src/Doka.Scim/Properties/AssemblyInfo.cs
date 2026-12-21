// WHY: The protocol package evaluates filters and patches with the core schema, collation and PRECIS internals instead
// of duplicating them; both packages ship with the same version.

[assembly: InternalsVisibleTo("Doka.Scim.Protocol")]
[assembly: InternalsVisibleTo("Doka.Scim.Tests")]
