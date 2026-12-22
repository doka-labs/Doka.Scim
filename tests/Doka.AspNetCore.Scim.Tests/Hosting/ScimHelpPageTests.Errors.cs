namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimHelpPageTests
{
    [Fact]
    public async Task GetHelp_AnyCaller_DescribesTheMembersOfTheErrorsTheServiceAnswersWith()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(), cancellationToken);
        var (status, error) = await host.AnswerAsync(HttpMethod.Get, "/Users?filter=userName%20eq", cancellationToken);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var page = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var members = string.Join(
            ", ",
            error
                .EnumerateObject()
                .Select(member => "<code>" + member.Name + "</code>"));

        Assert.Contains("Errors are JSON documents with the members " + members + ";", page, StringComparison.Ordinal);
        Assert.Contains(
            "<code>"
            + error
                .GetProperty("schemas")[0]
                .GetString()
            + "</code>",
            page,
            StringComparison.Ordinal);
    }
}
