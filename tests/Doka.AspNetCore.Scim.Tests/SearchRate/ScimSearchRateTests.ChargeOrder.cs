using Doka.AspNetCore.Scim.Hosting;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    private const string MalformedCount = "Users?count=broken";
    private const string RestrictedUriFilter = "Users?count=0&filter=externalId%20eq%20%22x%22";
    private const string MalformedBody = "{";
    private const string CollectionSearch = "Users/.search";
    private const int SmallTargetLimit = 64;
    private const int SmallBodyLimit = 16;
    private static readonly string s_longTarget = Users + "&excludedAttributes=" + new string('a', SmallTargetLimit);

    [Fact]
    public async Task Search_MalformedQueryWithinTheClientBudget_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);

        // Act
        var reply = await GetAsync(host, MalformedCount, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    [Fact]
    public async Task Search_PlainSearchAfterAMalformedQuery_Returns429BecauseTheMalformedQueryWasCharged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);
        await GetAsync(host, MalformedCount, "a", cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_RestrictedValueInTheQueryString_Returns403AsSensitive()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _access.RestrictsExternalIdInUri = true;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);

        // Act
        var reply = await GetAsync(host, RestrictedUriFilter, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Fact]
    public async Task Search_PlainSearchAfterARestrictedValueInTheQueryString_Returns429BecauseTheRefusalWasCharged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _access.RestrictsExternalIdInUri = true;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);
        await GetAsync(host, RestrictedUriFilter, "a", cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_RequestTargetBeyondTheHostLimit_Returns414()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(SingleSearchBudget(), SmallTarget, cancellationToken);

        // Act
        var reply = await GetAsync(host, s_longTarget, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestUriTooLong, reply.Status);
    }

    [Fact]
    public async Task Search_PlainSearchAfterARequestTargetBeyondTheHostLimit_Returns429BecauseTheRefusalWasCharged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(SingleSearchBudget(), SmallTarget, cancellationToken);
        await GetAsync(host, s_longTarget, "a", cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_RequestTargetBeyondTheHostLimitOfAnActorWithoutGrant_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _access.Revoked["a"] = true;
        var host = await StartAsync(SingleSearchBudget(), SmallTarget, cancellationToken);

        // Act
        var reply = await GetAsync(host, s_longTarget, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, reply.Status);
    }

    [Fact]
    public async Task PostSearch_MalformedBodyWithinTheClientBudget_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);

        // Act
        var reply = await PostAsync(host, CollectionSearch, "a", MalformedBody, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    [Fact]
    public async Task Search_PlainSearchAfterAMalformedBody_Returns429BecauseTheMalformedBodyWasCharged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);
        await PostAsync(host, CollectionSearch, "a", MalformedBody, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task PostSearch_MalformedBodyOfAnActorWithoutGrant_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _access.Revoked["a"] = true;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);

        // Act
        var reply = await PostAsync(host, CollectionSearch, "a", MalformedBody, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, reply.Status);
    }

    [Fact]
    public async Task PostSearch_BodyBeyondTheRouteLimit_Returns413()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _bodyLimit = SmallBodyLimit;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);

        // Act
        var reply = await PostAsync(host, CollectionSearch, "a", Search, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, reply.Status);
    }

    [Fact]
    public async Task Search_PlainSearchAfterABodyBeyondTheRouteLimit_Returns429BecauseTheRefusalWasCharged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _bodyLimit = SmallBodyLimit;
        var host = await StartAsync(SingleSearchBudget(), cancellationToken);
        await PostAsync(host, CollectionSearch, "a", Search, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    private static void SmallTarget(
        IServiceCollection services
    ) => services.AddSingleton(new ScimRequestTargetOptions { MaximumBytes = SmallTargetLimit });

    /// <summary>A client budget that admits one search and does not refill while a test runs.</summary>
    private static ScimSearchRateOptions SingleSearchBudget() => new()
    {
        Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromHours(1)),
    };
}
