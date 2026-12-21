// WHY: The database adapter tests run the sample's internal import, delivery and quickstart types against each
// engine instead of copying them into every test project.

[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.MySql.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.PostgreSql.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Sqlite.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.SqlServer.Tests")]
