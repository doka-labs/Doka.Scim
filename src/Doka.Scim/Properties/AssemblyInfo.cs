// WHY: The protocol package evaluates filters and patches with the core schema, collation and PRECIS internals instead
// of duplicating them; both packages ship with the same version.

[assembly: InternalsVisibleTo("Doka.Scim.Protocol")]
[assembly: InternalsVisibleTo("Doka.Scim.Tests")]

// WHY: The tests of the shipped assignment policy observe whether the policy loaded its list.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Tests")]
