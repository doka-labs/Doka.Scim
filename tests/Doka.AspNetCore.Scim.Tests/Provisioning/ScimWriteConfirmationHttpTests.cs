using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimWriteConfirmationHttpTests
{
    private const string IfMatch = "If-Match";
    private const string IfUnmodifiedSince = "If-Unmodified-Since";
    private const string PreconditionDetail = "A request precondition was not met.";

    private const string Patch = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"Changed"}]}""";

    private const string Replacement =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"subject","displayName":"Changed"}""";

    private const string CreatedAt = "Mon, 01 Jun 2026 12:00:00 GMT";
    private const string BeforeCreation = "Mon, 01 Jun 2026 11:59:59 GMT";

    private static readonly DateTimeOffset s_created = new(
        2026,
        6,
        1,
        12,
        0,
        0,
        TimeSpan.Zero);

    [Theory]
    [InlineData("PATCH", IfMatch)]
    [InlineData("PATCH", IfUnmodifiedSince)]
    [InlineData("PUT", IfMatch)]
    [InlineData("PUT", IfUnmodifiedSince)]
    public async Task Write_RepeatedUnderItsOriginalPrecondition_ConfirmsTheCommitWithoutJournalOrDeliveryRow(
        string method,
        string header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(Identity());
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var condition = Condition(header, version);
        var before = await CountsAsync(host, cancellationToken);
        using var first = await SendAsync(host, method, id, condition, cancellationToken);
        var committed = await first.Content.ReadAsStringAsync(cancellationToken);
        var afterCommit = await CountsAsync(host, cancellationToken);

        // Act
        using var repeated = await SendAsync(host, method, id, condition, cancellationToken);
        var confirmed = await repeated.Content.ReadAsStringAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal((before.Journal + 1, before.Outbox + 1), afterCommit);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(committed, confirmed);
        Assert.Equal(first.Headers.ETag, repeated.Headers.ETag);
        Assert.NotEqual(version, Version(after));
        Assert.Equal("Changed", Text(after, "displayName"));
        Assert.Equal(afterCommit, await CountsAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData(IfMatch, "absent", "absent")]
    [InlineData(IfUnmodifiedSince, "absent", "absent")]
    [InlineData(IfUnmodifiedSince, "absent", "bound")]
    [InlineData(IfUnmodifiedSince, "bound", "absent")]
    [InlineData(IfUnmodifiedSince, "bound", "other-operation")]
    [InlineData(IfUnmodifiedSince, "blank-operation", "blank-operation")]
    [InlineData(IfUnmodifiedSince, "blank-incarnation", "blank-incarnation")]
    [InlineData(IfUnmodifiedSince, "blank-revision", "blank-revision")]
    public async Task PatchUser_RepeatedWithoutTheBoundLogicalWriteOfTheCommit_Returns412WithoutEffect(
        string header,
        string committedIdentity,
        string repeatedIdentity
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(Identity(committedIdentity));
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var condition = Condition(header, version);
        await ArrangeCommitAsync(host, "PATCH", id, condition, cancellationToken);
        var committed = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);
        policy.LogicalWrite = Identity(repeatedIdentity);

        // Act
        using var repeated = await SendAsync(host, "PATCH", id, condition, cancellationToken);
        using var error = JsonDocument.Parse(await repeated.Content.ReadAsByteArrayAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, repeated.StatusCode);
        AssertError(error.RootElement, "412", PreconditionDetail);
        Assert.Null(repeated.Headers.ETag);
        Assert.Equal(Version(committed), Version(after));
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData("PATCH", IfMatch)]
    [InlineData("PATCH", IfUnmodifiedSince)]
    [InlineData("PUT", IfUnmodifiedSince)]
    public async Task Write_RepeatedUnderStrictWritePreconditions_Returns412DespiteTheProvenCommit(
        string method,
        string header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(Identity());
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var condition = Condition(header, version);
        await ArrangeCommitAsync(host, method, id, condition, cancellationToken);
        var committed = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);
        policy.StrictWritePreconditions = true;

        // Act
        using var repeated = await SendAsync(host, method, id, condition, cancellationToken);
        using var error = JsonDocument.Parse(await repeated.Content.ReadAsByteArrayAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, repeated.StatusCode);
        AssertError(error.RootElement, "412", PreconditionDetail);
        Assert.Equal(Version(committed), Version(after));
        Assert.Equal("Changed", Text(after, "displayName"));
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Fact]
    public async Task PatchUser_RepeatedAfterACommitUnderStrictWritePreconditions_Returns412WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(Identity());
        policy.StrictWritePreconditions = true;
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var condition = Condition(IfUnmodifiedSince, version);
        await ArrangeCommitAsync(host, "PATCH", id, condition, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);
        policy.StrictWritePreconditions = false;

        // Act
        using var repeated = await SendAsync(host, "PATCH", id, condition, cancellationToken);
        using var error = JsonDocument.Parse(await repeated.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, repeated.StatusCode);
        AssertError(error.RootElement, "412", PreconditionDetail);
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData(IfMatch)]
    [InlineData(IfUnmodifiedSince)]
    public async Task DeleteUser_RepeatedAfterTheCommittedDelete_Returns404WithoutJournalOrDeliveryRow(
        string header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(Identity()), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var condition = Condition(header, version);
        var before = await CountsAsync(host, cancellationToken);
        using var first = await SendAsync(host, "DELETE", id, condition, cancellationToken);
        var afterDelete = await CountsAsync(host, cancellationToken);

        // Act
        using var repeated = await SendAsync(host, "DELETE", id, condition, cancellationToken);
        using var error = JsonDocument.Parse(await repeated.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal((before.Journal + 1, before.Outbox + 1), afterDelete);
        Assert.Equal(HttpStatusCode.NotFound, repeated.StatusCode);
        AssertError(error.RootElement, "404", "Resource not found.");
        Assert.Equal(afterDelete, await CountsAsync(host, cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
    }

    [Theory]
    [InlineData(IfMatch)]
    [InlineData(IfUnmodifiedSince)]
    public async Task DeleteUser_ObsoletePreconditionUnderALogicalWrite_Returns412AndKeepsTheUser(
        string header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(Identity()), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var condition = Condition(header, version);
        await ArrangeCommitAsync(host, "PATCH", id, condition, cancellationToken);
        var committed = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);

        // Act
        using var rejected = await SendAsync(host, "DELETE", id, condition, cancellationToken);
        using var error = JsonDocument.Parse(await rejected.Content.ReadAsByteArrayAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, rejected.StatusCode);
        AssertError(error.RootElement, "412", PreconditionDetail);
        Assert.Equal(Version(committed), Version(after));
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData("PATCH", IfMatch)]
    [InlineData("PATCH", IfUnmodifiedSince)]
    [InlineData("PUT", IfMatch)]
    public async Task Write_RepeatedAfterTheKeyRingWasLost_Returns503WithoutEffect(
        string method,
        string header
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var keys = new ScimReplaceableKeyRing();
        var policy = Policy(Identity(), keys);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var condition = Condition(header, version);
        await ArrangeCommitAsync(host, method, id, condition, cancellationToken);
        var committed = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);
        keys.Replace();

        // Act
        using var repeated = await SendAsync(host, method, id, condition, cancellationToken);
        using var error = JsonDocument.Parse(await repeated.Content.ReadAsByteArrayAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, repeated.StatusCode);
        AssertError(error.RootElement, "503", "Conditional write evidence protection is unavailable.");
        Assert.Null(repeated.Headers.ETag);
        Assert.Equal(Version(committed), Version(after));
        Assert.Equal("Changed", Text(after, "displayName"));
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Fact]
    public async Task PatchUser_RepeatedWithTheKeyRingOfTheCommit_ConfirmsTheCommit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var keys = new ScimReplaceableKeyRing();
        await using var host = await ScimProviderTestHost.StartAsync(Policy(Identity(), keys), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var condition = Condition(IfMatch, version);
        await ArrangeCommitAsync(host, "PATCH", id, condition, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);

        // Act
        using var repeated = await SendAsync(host, "PATCH", id, condition, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Write_ObsoleteIfMatchOnAnEffectiveChange_StoresNeitherJournalNorDeliveryRow(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(null), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);

        // Act
        using var rejected = await SendAsync(host, method, id, (IfMatch, "\"obsolete\""), cancellationToken);
        using var error = JsonDocument.Parse(await rejected.Content.ReadAsByteArrayAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, rejected.StatusCode);
        AssertError(error.RootElement, "412", PreconditionDetail);
        Assert.Equal(version, Version(after));
        Assert.Null(Text(after, "displayName"));
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Theory]
    [InlineData("PATCH", HttpStatusCode.OK)]
    [InlineData("PUT", HttpStatusCode.OK)]
    [InlineData("DELETE", HttpStatusCode.NoContent)]
    public async Task Write_CurrentIfMatchOnAnEffectiveChange_StoresOneJournalAndOneDeliveryRow(
        string method,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(null), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);

        // Act
        using var accepted = await SendAsync(host, method, id, (IfMatch, version), cancellationToken);

        // Assert
        Assert.Equal(expected, accepted.StatusCode);
        Assert.Equal((counts.Journal + 1, counts.Outbox + 1), await CountsAsync(host, cancellationToken));
    }

    [Fact]
    public async Task PatchUser_IfUnmodifiedSinceBeforeTheHostSuppliedChangeTime_Returns412WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Policy(Identity()), cancellationToken);
        var (id, version) = await CreateAsync(host, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);

        // Act
        using var rejected = await SendAsync(host, "PATCH", id, (IfUnmodifiedSince, BeforeCreation), cancellationToken);

        using var error = JsonDocument.Parse(await rejected.Content.ReadAsByteArrayAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.PreconditionFailed, rejected.StatusCode);
        AssertError(error.RootElement, "412", PreconditionDetail);
        Assert.Equal(version, Version(after));
        Assert.Equal(counts, await CountsAsync(host, cancellationToken));
    }

    [Fact]
    public async Task PatchUser_IfUnmodifiedSinceWithoutAHostSuppliedChangeTime_AppliesTheChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = Policy(Identity(), clock: false);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);
        var counts = await CountsAsync(host, cancellationToken);

        // Act
        using var accepted = await SendAsync(host, "PATCH", id, (IfUnmodifiedSince, BeforeCreation), cancellationToken);

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal("Changed", Text(after, "displayName"));
        Assert.Equal((counts.Journal + 1, counts.Outbox + 1), await CountsAsync(host, cancellationToken));
    }
}
