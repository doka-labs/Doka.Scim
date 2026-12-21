using System.Net.Http.Headers;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    private const string ReferenceFirstPage = "Users?count=1";

    [Fact]
    public async Task List_ReferenceCursorPageWithoutACondition_StoresANewCursorReference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stored = await ArrangeIssuedCursorAsync(cancellationToken);

        // Act
        using var response = await SendConditionalAsync(ReferenceFirstPage, null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(
            (await ReadCursorKeysAsync(cancellationToken))
            .Except(stored, StringComparer.Ordinal)
            .ToArray());
    }

    [Fact]
    public async Task List_ReferenceCursorPageWhoseConditionMatches_Returns304WithoutStoringTheCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stored = await ArrangeIssuedCursorAsync(cancellationToken);

        // Act
        using var response = await SendConditionalAsync(ReferenceFirstPage, ("If-None-Match", "*"), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
        Assert.Equal(stored, await ReadCursorKeysAsync(cancellationToken));
    }

    [Fact]
    public async Task List_ReferenceCursorPageWhoseConditionFails_Returns412WithoutStoringTheCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stored = await ArrangeIssuedCursorAsync(cancellationToken);

        // Act
        using var response = await SendConditionalAsync(
            ReferenceFirstPage,
            ("If-Match", "\"missing\""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(stored, await ReadCursorKeysAsync(cancellationToken));
    }

    [Fact]
    public async Task List_MalformedConditionOnTheCollection_Returns400WithTheConditionDetailWithoutStoringTheCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var stored = await ArrangeIssuedCursorAsync(cancellationToken);

        // Act
        using var response = await SendConditionalAsync(
            ReferenceFirstPage,
            ("If-None-Match", "unquoted"),
            cancellationToken);

        var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Invalid entity tag condition.", (string?)body["detail"]);
        Assert.False(body.ContainsKey("scimType"));
        Assert.Equal(stored, await ReadCursorKeysAsync(cancellationToken));
    }

    /// <summary>
    ///     Issues one reference cursor, so the cursor authorization of the caller is stored, and returns the stored
    ///     keys.
    /// </summary>
    private async Task<List<string>> ArrangeIssuedCursorAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "first", "second");
        using var issued = await SendConditionalAsync(ReferenceFirstPage, null, cancellationToken);
        issued.EnsureSuccessStatusCode();

        return await ReadCursorKeysAsync(cancellationToken);
    }

    /// <summary>Reads a page under the reference cursor grant with an optional request condition.</summary>
    private async Task<HttpResponseMessage> SendConditionalAsync(
        string path,
        (string Name, string Value)? condition,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "reference");
        if (condition is { } field)
        {
            request.Headers.TryAddWithoutValidation(field.Name, field.Value);
        }

        return await Client.SendAsync(request, cancellationToken);
    }
}
