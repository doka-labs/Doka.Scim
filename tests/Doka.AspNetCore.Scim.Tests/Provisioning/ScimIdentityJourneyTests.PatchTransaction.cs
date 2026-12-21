namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string LifecycleRoot = "/lifecycle/";
    private const string PatchOrderActor = "cache-no-store";

    private const string PatchEnvelope = """{"schemas":"""
        + """["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":""";

    private const string UnexpectedDisplayName = """{"op":"replace","path":"displayName","value":"unexpected"}""";

    private const string ExtensionColourSequence = """
        {"op":"add","path":"urn:example:asset:details:colour","value":"red"},
        {"op":"remove","path":"urn:example:asset:details:colour"},
        {"op":"add","path":"urn:example:asset:details:colour","value":"blue"}
        """;

    [Fact]
    public async Task GetServiceProviderConfig_PatchEnabled_AdvertisesPatchSupport()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        EnablePatchCapabilities();

        // Act
        using var config = await SendAsync(
            HttpMethod.Get,
            LifecycleRoot + "ServiceProviderConfig",
            PatchOrderActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);
        using var capabilities = await ReadAsync(config, cancellationToken);
        Assert.True(
            capabilities
                .RootElement
                .GetProperty("patch")
                .GetProperty("supported")
                .GetBoolean());
    }

    [Theory]
    [InlineData("""{"op":"remove"}""", "noTarget")]
    [InlineData("""{"op":"remove","path":42}""", "invalidPath")]
    [InlineData("""{"op":"remove","path":null}""", "noTarget")]
    [InlineData("""{"op":"remove","path":"emails[type pr].value.extra"}""", "invalidPath")]
    [InlineData("""{"op":"remove","path":"emails[0]"}""", "invalidFilter")]
    public async Task PatchUser_ValidChangeFollowedByAMalformedOperation_RejectsTheRequestAtomically(
        string operation,
        string errorType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        EnablePatchCapabilities();
        var (path, createdTag, baseline) = await CreatePatchOrderUserAsync(cancellationToken);
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
             {"op":"replace","path":"title","value":"uncommitted"},{{operation}}]}
            """;

        // Act
        using var invalid = await SendAsync(HttpMethod.Patch, path, PatchOrderActor, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var error = await ReadAsync(invalid, cancellationToken);
        Assert.Equal(
            errorType,
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var get = await SendAsync(HttpMethod.Get, path, PatchOrderActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(createdTag, get.Headers.ETag);
        using var unchanged = await ReadAsync(get, cancellationToken);
        Assert.True(JsonElement.DeepEquals(baseline, unchanged.RootElement));
    }

    [Fact]
    public async Task PatchUser_DependentOperationsInOneRequest_AppliesThemInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        EnablePatchCapabilities();
        var (path, _, _) = await CreatePatchOrderUserAsync(cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
             {"op":"add","value":{"emails":[{"value":"old@example.org","type":"work"}]}},
             {"op":"replace","path":"emails[type eq \"work\"].value","value":"new@example.org"},
             {"op":"remove","path":"emails[value eq \"new@example.org\"]"},
             {"op":"replace","value":{"title":"committed"}}]}
            """;

        // Act
        using var changed = await SendAsync(HttpMethod.Patch, path, PatchOrderActor, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var updated = await ReadAsync(changed, cancellationToken);
        Assert.Equal(
            "committed",
            updated
                .RootElement
                .GetProperty("title")
                .GetString());

        Assert.False(updated.RootElement.TryGetProperty("emails", out _));
        using var current = await SendAsync(HttpMethod.Get, path, PatchOrderActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        using var persisted = await ReadAsync(current, cancellationToken);
        Assert.True(JsonElement.DeepEquals(updated.RootElement, persisted.RootElement));
    }

    private void EnablePatchCapabilities() => App.Services.GetRequiredService<Access>()
        .Capabilities = new ScimServiceCapabilities(
        [new ScimAuthenticationScheme("test", "Test", "Test authentication.")],
        patch: true,
        etag: true);

    private async Task<(string Path, EntityTagHeaderValue? ETag, JsonElement Baseline)> CreatePatchOrderUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            LifecycleRoot + "Users",
            PatchOrderActor,
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"patch-order","title":"initial"}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var baseline = await ReadAsync(created, cancellationToken);

        return (LifecycleRoot
            + "Users/"
            + baseline
                .RootElement
                .GetProperty("id")
                .GetString(), created.Headers.ETag, baseline.RootElement.Clone());
    }

    [Fact]
    public async Task PatchUser_AddingAStringToAComplexAttribute_Returns400InvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateNamedPatchUserAsync(cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
             {"op":"add","path":"name","value":"invalid"}]}
            """;

        // Act
        using var malformed = await SendAsync(HttpMethod.Patch, path, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        using var error = await ReadAsync(malformed, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task PatchUser_PathlessAddWithComplexAndScalarFields_MergesChildrenAndReplacesOnlySuppliedScalars()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateNamedPatchUserAsync(cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
             {"op":"add","value":{"nickName":"new","title":"added","name":{"givenName":"Updated"}}},
             {"op":"add","path":"name","value":{"middleName":"Middle"}}]}
            """;

        // Act
        using var updated = await SendAsync(HttpMethod.Patch, path, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var result = await ReadAsync(updated, cancellationToken);
        using var get = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var stored = await ReadAsync(get, cancellationToken);
        Assert.True(JsonElement.DeepEquals(result.RootElement, stored.RootElement));
        Assert.Equal(
            "new",
            stored
                .RootElement
                .GetProperty("nickName")
                .GetString());

        Assert.Equal(
            "added",
            stored
                .RootElement
                .GetProperty("title")
                .GetString());

        var name = stored.RootElement.GetProperty("name");
        Assert.Equal(
            "Updated",
            name
                .GetProperty("givenName")
                .GetString());

        Assert.Equal(
            "Middle",
            name
                .GetProperty("middleName")
                .GetString());

        Assert.Equal(
            "Retained",
            name
                .GetProperty("familyName")
                .GetString());
    }

    private async Task<string> CreateNamedPatchUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"name-patch",
             "name":{"givenName":"Original","familyName":"Retained"},"nickName":"old"}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);

        return "Users/"
            + original
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private async Task<int> CountJournalEntriesAsync(
        CancellationToken cancellationToken
    )
    {
        await using var lifetime = App.Services.CreateAsyncScope();

        return await lifetime
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);
    }

    [Theory]
    [InlineData("""{"Operations":[""" + UnexpectedDisplayName + "]}", "invalidSyntax")]
    [InlineData(
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"Operations":[""" + UnexpectedDisplayName + "]}",
        "invalidSyntax")]
    [InlineData("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"]}""", "invalidSyntax")]
    [InlineData(PatchEnvelope + "[]}", "invalidSyntax")]
    [InlineData(PatchEnvelope + UnexpectedDisplayName + "}", "invalidSyntax")]
    [InlineData(PatchEnvelope + """[{"path":"displayName","value":"unexpected"}]}""", "invalidSyntax")]
    [InlineData(PatchEnvelope + """[{"op":"add","op":"remove","path":"displayName"}]}""", null)]
    [InlineData(PatchEnvelope + """[{"op":"move","from":"emails[0]","path":"emails[1]"}]}""", "invalidSyntax")]
    [InlineData(PatchEnvelope + """[{"op":"remove","path":"emails[0]"}]}""", "invalidFilter")]
    [InlineData(PatchEnvelope + """[{"op":"remove"}]}""", "noTarget")]
    public async Task PatchUser_MalformedEnvelopeOrOperation_Returns400WithoutChange(
        string body,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = "Users/" + await CreateUserAsync("cache", "patch-grammar", cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, before.StatusCode);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, path, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "400",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            expected,
            error.RootElement.TryGetProperty("scimType", out var scimType)
                ? scimType.GetString()
                : null);

        using var unchanged = await RevalidateAsync(path, "cache", before.Headers.ETag, cancellationToken);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
    }

    [Fact]
    public async Task PatchAsset_ExtensionSequenceWithAForbiddenImmutableChange_RejectsEveryOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, beforeTag, initial) = await CreateSerialAssetAsync(cancellationToken);
        var count = await CountJournalEntriesAsync(cancellationToken);

        // Act
        using var failed = await PatchAssetSequenceAsync(
            path,
            """,{"op":"replace","path":"serials","value":["changed"]}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        using var error = await ReadAsync(failed, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var afterFailure = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, afterFailure.StatusCode);
        Assert.Equal(beforeTag, afterFailure.Headers.ETag);
        using var unchanged = await ReadAsync(afterFailure, cancellationToken);
        Assert.True(JsonElement.DeepEquals(initial, unchanged.RootElement));
        Assert.Equal(count, await CountJournalEntriesAsync(cancellationToken));
    }

    [Fact]
    public async Task PatchAsset_AddRemoveAddOnANewExtension_CommitsOneRevisionWithTheLastValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (path, beforeTag, _) = await CreateSerialAssetAsync(cancellationToken);
        var count = await CountJournalEntriesAsync(cancellationToken);

        // Act
        using var applied = await PatchAssetSequenceAsync(path, "", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        using var result = await ReadAsync(applied, cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.NotEqual(beforeTag, read.Headers.ETag);
        using var committed = await ReadAsync(read, cancellationToken);
        Assert.True(JsonElement.DeepEquals(result.RootElement, committed.RootElement));
        Assert.Contains(
            committed
                .RootElement
                .GetProperty("schemas")
                .EnumerateArray(),
            schema => schema.ValueEquals(s_details.Id));

        Assert.Equal(
            "blue",
            committed
                .RootElement
                .GetProperty(s_details.Id)
                .GetProperty("colour")
                .GetString());

        Assert.Equal(count + 1, await CountJournalEntriesAsync(cancellationToken));
    }

    private async Task<(string Path, EntityTagHeaderValue? ETag, JsonElement Initial)> CreateSerialAssetAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "cache",
            """{"schemas":["urn:example:asset"],"serials":["fixed"]}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);
        var path = "/custom/Assets/"
            + original
                .RootElement
                .GetProperty("id")
                .GetString();

        using var before = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, before.StatusCode);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        using var initial = await ReadAsync(before, cancellationToken);

        return (path, before.Headers.ETag, initial.RootElement.Clone());
    }

    private Task<HttpResponseMessage> PatchAssetSequenceAsync(
        string path,
        string tail,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        path,
        "cache",
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + ExtensionColourSequence
        + tail
        + "]}",
        cancellationToken);
}
