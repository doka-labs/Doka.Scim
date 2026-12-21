// WHY: The shared journeys and fixtures stay internal; the test applications that run them are their only callers.

[assembly: InternalsVisibleTo("Doka.AspNetCore.Scim.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.MySql.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.PostgreSql.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.SqlServer.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Sqlite.Tests")]
[assembly: InternalsVisibleTo("Doka.EntityFrameworkCore.Scim.Tests")]
