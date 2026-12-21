using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

internal sealed class ScimSqliteInventory : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    private ScimSqliteInventory(
        SqliteConnection connection,
        DbContextOptions options
    )
    {
        _connection = connection;
        Options = options;
        Db = new DbContext(options);
    }

    internal DbContextOptions Options { get; }
    internal DbContext Db { get; }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _connection.DisposeAsync();
    }

    internal static Task<ScimSqliteInventory> OpenAsync(
        CancellationToken cancellationToken
    ) => OpenAsync(string.Empty, cancellationToken);

    internal static async Task<ScimSqliteInventory> OpenAsync(
        string tablePrefix,
        CancellationToken cancellationToken
    )
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var inventory = new ScimSqliteInventory(
            connection,
            new DbContextOptionsBuilder()
                .UseSqlite(connection, provider => provider.UseScim())
                .UseScimStore(tablePrefix)
                .Options);

        await inventory.Db.Database.EnsureCreatedAsync(cancellationToken);

        return inventory;
    }

    internal static string IdOf(
        ScimResourceSnapshot snapshot
    ) => Assert.IsType<string>(
        snapshot
            .Resource
            .GetProperty("id")
            .GetString(),
        exactMatch: false);

    internal static async Task ArrangeRefusalAsync(
        Func<Task> attempt
    )
    {
        try
        {
            await attempt();
        }
        catch (ScimProtocolException)
        {
            return;
        }

        throw new InvalidOperationException("The arranged request was expected to be refused.");
    }

    internal Task<int> JournalCountAsync(
        CancellationToken cancellationToken
    ) => Db
        .Set<ScimJournalEntry>()
        .CountAsync(cancellationToken);
}
