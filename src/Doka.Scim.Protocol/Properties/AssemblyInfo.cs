// WHY: The HTTP layer binds requests to the protocol engine through its internal request and response models; both
// packages ship with the same version.

[assembly: InternalsVisibleTo("Doka.AspNetCore.Scim")]

// WHY: The EF store translates the internal filter, patch and search models to relational queries; both packages ship
// with the same version.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim")]
[assembly: InternalsVisibleTo("Doka.Scim.Protocol.Tests")]

// WHY: The store specifications drive the transport-free resource operation with a hand-built context and a real
// store.
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Specification")]
