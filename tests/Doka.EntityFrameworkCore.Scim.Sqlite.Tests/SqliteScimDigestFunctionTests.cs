namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimDigestFunctionTests
{
    // WHY: Two queries across a closed and reopened host connection are one sequence; the contract is that the store
    // installs the deterministic digest function again for every new connection lifetime.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SqlQuery_DigestAcrossHostConnectionLifetimes_TranslatesAndReinstallsTheDeterministicFunction(
        bool openBeforeContext
    )
    {
        // Arrange
        const string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        if (openBeforeContext)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder()
            .UseSqlite(connection, provider => provider.UseScim())
            .UseScimStore()
            .Options;

        var lifetimes = new List<(string Sql, string Value, long Flags)>();

        // Act
        for (var iteration = 0; iteration < 2; iteration++)
        {
            await using var db = new DbContext(options);
            var input = db.Database.SqlQuery<string>($"SELECT 'abc' AS Value");
            var matched = input.Where(value => ScimRelationalHash.Sha256Ascii(value) == expected);
            var value = await matched.SingleAsync(cancellationToken);
            var deterministic = db.Database.SqlQuery<long>(
                $"SELECT flags AS Value FROM pragma_function_list WHERE name = 'doka_scim_sha256_ascii'");

            lifetimes.Add((matched.ToQueryString(), value, await deterministic.SingleAsync(cancellationToken)));
            await connection.CloseAsync();
            if (openBeforeContext)
            {
                await connection.OpenAsync(cancellationToken);
            }
        }

        // Assert
        Assert.Equal(2, lifetimes.Count);
        Assert.All(
            lifetimes,
            lifetime =>
            {
                Assert.Contains("doka_scim_sha256_ascii(", lifetime.Sql, StringComparison.Ordinal);
                Assert.Equal("abc", lifetime.Value);
                Assert.True((lifetime.Flags & 2048L) != 0, $"Expected the deterministic flag, found {lifetime.Flags}.");
            });
    }
}
