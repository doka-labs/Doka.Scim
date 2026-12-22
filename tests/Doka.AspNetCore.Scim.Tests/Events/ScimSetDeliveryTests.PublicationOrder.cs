namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    // WHY: The host clock of the test stands still, so every publication has the same creation time and only the
    // stage keeps the order of the writes.
    [Fact]
    public async Task Create_EightUsersAtTheSameClockTime_PublishesThemInTheOrderOfTheWrites()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        List<string?> written = [];

        // Act
        for (var index = 0; index < 8; index++)
        {
            var created = await host.Resources.CreateAsync(
                s_source,
                ScimIdentityResourceTypes.User,
                UserInput(
                    FormattableString.Invariant(
                        $$"""
                        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"order{{index}}"}
                        """)),
                cancellationToken);

            written.Add("/Users/" + ResourceId(created.Resource));
        }

        var published = await ReadPublishedClaimsAsync(host, "combined", cancellationToken);

        // Assert
        Assert.Equal(
            written,
            published
                .Select(SubjectUri)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToList());
    }
}
