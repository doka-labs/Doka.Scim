namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string AtRestPasswordText = "At-Rest-Fixture-2026!";

    private const string AtRestUser = $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"at-rest-deferred",
         "password":"{{AtRestPasswordText}}"}
        """;

    [Fact]
    public async Task PostUser_DeferredWithAPassword_PersistsNoCleartextPassword()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var txn = await AcceptAsync("Users", AtRestUser, cancellationToken);
        var pending = await ReadOperationColumnsAsync(cancellationToken);
        _authority.CanRun = true;

        // Act
        var completion = await ReadSignedCompletionAsync("AsyncResults/" + txn, cancellationToken);
        var completed = await ReadOperationColumnsAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "201",
            completion
                .GetProperty("status")
                .GetString());

        Assert.NotEmpty(pending);
        Assert.DoesNotContain(pending.Concat(completed), ContainsTheCleartext);
        Assert.True(await HasPasswordAsync("at-rest-deferred", cancellationToken));
    }

    private static bool ContainsTheCleartext(
        byte[] column
    ) => column
            .AsSpan()
            .IndexOf(Encoding.UTF8.GetBytes(AtRestPasswordText))
        >= 0
        || column
            .AsSpan()
            .IndexOf(Encoding.Unicode.GetBytes(AtRestPasswordText))
        >= 0;

    private async Task<List<byte[]>> ReadOperationColumnsAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        var rows = await db
            .Set<ScimAsyncOperation>()
            .ToListAsync(cancellationToken);

        return rows
            .SelectMany(row => db
                .Entry(row)
                .Properties
                .Select(property => property.CurrentValue switch
                {
                    byte[] bytes => bytes,
                    string text => Encoding.UTF8.GetBytes(text),
                    _ => [],
                }))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToList();
    }
}
