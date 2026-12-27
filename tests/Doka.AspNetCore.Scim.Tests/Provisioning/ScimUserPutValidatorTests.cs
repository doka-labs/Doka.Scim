using Doka.AspNetCore.Scim.Conditions;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>The validator headers of the mounted SCIM resource routes, separate for each header and rule.</summary>
public sealed class ScimUserPutValidatorTests
{
    // WHY: The store returns the email domain in lower case, so the stored representation differs from this body.
    private const string Transformed = $$"""
        {"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"subject",
        "emails":[{"value":"ada@MAIL.example","type":"work"}]}
        """;

    private const string Rename = $$"""
        {"schemas":["{{ScimTestExchange.PatchSchema}}"],
        "Operations":[{"op":"replace","path":"displayName","value":"Renamed"}]}
        """;

    private static readonly DateTimeOffset s_modified = new(
        2026,
        6,
        1,
        12,
        0,
        0,
        TimeSpan.Zero);

    [Theory]
    [InlineData(ScimPutValidatorRule.Rfc7644EntityTagHeader, true)]
    [InlineData(ScimPutValidatorRule.Rfc7644EntityTagHeader, false)]
    [InlineData(ScimPutValidatorRule.Rfc9110UntransformedOnly, true)]
    [InlineData(ScimPutValidatorRule.Rfc9110UntransformedOnly, false)]
    public async Task PutUser_TransformedBody_AnswersWithoutLastModified(
        ScimPutValidatorRule rule,
        bool dated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(rule, dated), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(
            HttpMethod.Put,
            "/Users/" + created.Id(),
            cancellationToken,
            Transformed);

        var stored = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Content.Headers.LastModified);
        Assert.Equal(
            "ada@mail.example",
            stored
                .GetProperty("emails")[0]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PutUser_DefaultRule_AnswersWithTheEntityTagOfTheFollowingGet(
        bool dated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            Policy(ScimPutValidatorRule.Rfc7644EntityTagHeader, dated),
            cancellationToken);

        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Put, path, cancellationToken, Transformed);
        using var following = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.Equal(following.Headers.ETag, response.Headers.ETag);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PutUser_HttpRule_AnswersWithoutAnEntityTagButKeepsTheVersion(
        bool dated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            Policy(ScimPutValidatorRule.Rfc9110UntransformedOnly, dated),
            cancellationToken);

        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Put, path, cancellationToken, Transformed);
        var answer = await response.ReadJsonAsync(cancellationToken);
        using var following = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Equal(following.Headers.ETag?.ToString(), answer.Version());
    }

    [Theory]
    [InlineData("GET", ScimPutValidatorRule.Rfc7644EntityTagHeader)]
    [InlineData("GET", ScimPutValidatorRule.Rfc9110UntransformedOnly)]
    [InlineData("HEAD", ScimPutValidatorRule.Rfc7644EntityTagHeader)]
    [InlineData("HEAD", ScimPutValidatorRule.Rfc9110UntransformedOnly)]
    [InlineData("PATCH", ScimPutValidatorRule.Rfc7644EntityTagHeader)]
    [InlineData("PATCH", ScimPutValidatorRule.Rfc9110UntransformedOnly)]
    public async Task User_MethodOtherThanPut_AnswersWithBothValidators(
        string method,
        ScimPutValidatorRule rule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(rule, true), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(
            new HttpMethod(method),
            "/Users/" + created.Id(),
            cancellationToken,
            method == "PATCH"
                ? Rename
                : null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.Equal(s_modified, response.Content.Headers.LastModified);
    }

    [Theory]
    [InlineData(ScimPutValidatorRule.Rfc7644EntityTagHeader)]
    [InlineData(ScimPutValidatorRule.Rfc9110UntransformedOnly)]
    public async Task PostUser_TransformedBody_AnswersWithBothValidators(
        ScimPutValidatorRule rule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(rule, true), cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Post, "/Users", cancellationToken, Transformed);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.Equal(s_modified, response.Content.Headers.LastModified);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.PreconditionFailed)]
    public async Task PutUser_RepeatedUnderItsOriginalIfMatch_SucceedsOnlyWithProofAndWithoutLastModified(
        bool identified,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                RepresentationLastModified = (_, _) => s_modified,
                LogicalWrite = identified
                    ? new ScimLogicalWriteIdentity("operation", "incarnation", "revision")
                    : null,
            },
            cancellationToken);

        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();
        using var original = await host.ExchangeAsync(
            HttpMethod.Put,
            path,
            cancellationToken,
            Transformed,
            ifMatch: created.Version());

        // Act
        using var repeated = await host.ExchangeAsync(
            HttpMethod.Put,
            path,
            cancellationToken,
            Transformed,
            ifMatch: created.Version());

        // Assert
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        Assert.Equal(expected, repeated.StatusCode);
        Assert.Null(repeated.Content.Headers.LastModified);
        Assert.Equal(
            identified
                ? original.Headers.ETag
                : null,
            repeated.Headers.ETag);
    }

    private static ScimProviderTestPolicy Policy(
        ScimPutValidatorRule rule,
        bool dated
    ) => new()
    {
        RepresentationLastModified = dated
            ? (_, _) => s_modified
            : null,
        ConfigureServices = services => services.AddSingleton(new ScimPutValidatorOptions { Rule = rule }),
    };
}
