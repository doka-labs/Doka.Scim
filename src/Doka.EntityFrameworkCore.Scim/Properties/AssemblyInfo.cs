// WHY: The database adapters register the engine rules and, on SQL Server, engine-specific strategies for the shared
// internal store model; all packages ship with the same version.

[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.MySql")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.PostgreSql")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Sqlite")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.SqlServer")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Specification")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.MySql.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.PostgreSql.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.SqlServer.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Sqlite.Tests")]
