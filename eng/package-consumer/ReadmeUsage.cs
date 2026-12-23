using System;
using System.Data.Common;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Doka.AspNetCore.Scim;
using Doka.EntityFrameworkCore.Scim;
using Doka.EntityFrameworkCore.Scim.MySql;
using Doka.EntityFrameworkCore.Scim.PostgreSql;
using Doka.EntityFrameworkCore.Scim.Sqlite;
using Doka.EntityFrameworkCore.Scim.SqlServer;
using Doka.Scim;
using Doka.Scim.Protocol.Provisioning;
using Doka.Scim.Protocol.Resources;
using Doka.Scim.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

internal static partial class ReadmeUsage
{
    static string UsersEndpoint()
    {
        return ScimIdentityResourceTypes.User.Endpoint;
    }

    static ScimAttributeDefinition AvatarDigest()
    {
        return new ScimAttributeDefinition("avatarDigest", ScimAttributeType.Binary,
            description: "Image digest encoded as Base64url (RFC 4648 section 5).")
        {
            BinaryEncoding = ScimBinaryEncoding.Base64Url
        };
    }

    static string ReadUserName()
    {
        var user = ScimIdentityResourceTypes.User;
        var request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemas = new[] { user.BaseSchema.Id }, userName = "example"
        });
        var input = ScimResourceInputValidator.Parse(request, user);

        return input.WritableAttributes.GetProperty("userName").GetString()
            ?? throw new InvalidOperationException("The validator binds userName as a string.");
    }

    static void MapEndpoints(WebApplication app)
    {
        app.MapGroup("/scim/v2").MapScimProvider();
    }

    static HttpRequestMessage CreateTestRequest()
    {
        var user = ScimTestRequests.User();
        return ScimTestRequests.Create(HttpMethod.Post, new Uri("/scim/v2/Users", UriKind.Relative), user);
    }

    static void AddStore<TContext>(IServiceCollection services) where TContext : DbContext
    {
        services.AddScimResourceStore<TContext>("MyApp_");
    }

    static void ConfigureMySql(DbContextOptionsBuilder options, string connectionString)
    {
        options.UseScimMySql(connectionString, tablePrefix: "MyApp_");
    }

    static void ConfigureMySqlServer(DbContextOptionsBuilder options, string connectionString)
    {
        options.UseScimMySql(connectionString, tablePrefix: "MyApp_",
            serverVersion: Doka.EntityFrameworkCore.MySql.MySqlServerVersion.MySql(new Version(9, 7, 4)));
    }

    static void ConfigurePostgreSql(DbContextOptionsBuilder options, string connectionString)
    {
        options.UseScimPostgreSql(connectionString, tablePrefix: "MyApp_");
    }

    static void ConfigureSqlite(DbContextOptionsBuilder options, string connectionString)
    {
        options.UseScimSqlite(connectionString, tablePrefix: "MyApp_");
    }

    static void ConfigureSqlite(DbContextOptionsBuilder options, DbConnection connection)
    {
        options.UseScimSqliteConnection(connection, tablePrefix: "MyApp_");
    }

    static void ConfigureSqlServer(DbContextOptionsBuilder options, string connectionString)
    {
        options.UseScimSqlServer(connectionString, tablePrefix: "MyApp_");
    }

    static DbContextOptions<TContext> CreateTypedOptions<TContext>(string engine, string connectionString)
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>();

        return engine switch
        {
            "mariadb" => options.UseScimMySql(connectionString).Options,
            "mysql" => options.UseScimMySql(connectionString,
                serverVersion: Doka.EntityFrameworkCore.MySql.MySqlServerVersion.MySql(new Version(9, 7))).Options,
            "postgres" => options.UseScimPostgreSql(connectionString).Options,
            "sqlite" => options.UseScimSqlite(connectionString).Options,
            "sqlserver" => options.UseScimSqlServer(connectionString).Options,
            _ => throw new ArgumentOutOfRangeException(nameof(engine))
        };
    }
}
