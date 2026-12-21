namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EmptyImmutableAsset =
        """{"schemas":["urn:example:asset"],"serials":[],"seal":{"code":"X","stamp":"client"}}""";

    private const string AssignedImmutableAsset =
        """{"schemas":["urn:example:asset"],"serials":["123"],"seal":{"code":"X","stamp":"client"}}""";

    private const string LabeledImmutableAsset =
        """{"schemas":["urn:example:asset"],"serials":[],"seal":{"code":"X","label":"Alpha"}}""";

    [Fact]
    public async Task PostCustomResource_ReadOnlySubattributeSubmitted_OmitsIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "source-a",
            EmptyImmutableAsset,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);
        Assert.False(
            original
                .RootElement
                .GetProperty("seal")
                .TryGetProperty("stamp", out _));
    }

    [Fact]
    public async Task PutCustomResource_FirstAssignmentOfAnEmptyImmutableList_StoresIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateCustomAssetAsync(EmptyImmutableAsset, cancellationToken);

        // Act
        using var assigned = await SendAsync(
            HttpMethod.Put,
            path,
            "source-a",
            AssignedImmutableAsset,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        await AssertImmutableAssetAsync(path, cancellationToken);
    }

    [Theory]
    [InlineData("""{"schemas":["urn:example:asset"],"serials":[],"seal":{"code":"X"}}""")]
    [InlineData("""{"schemas":["urn:example:asset"],"serials":["123"],"seal":{"code":"Y"}}""")]
    public async Task PutCustomResource_ChangingAssignedImmutableData_ReturnsMutabilityWithoutChange(
        string conflicting
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateCustomAssetAsync(EmptyImmutableAsset, cancellationToken);
        using var assigned = await SendAsync(
            HttpMethod.Put,
            path,
            "source-a",
            AssignedImmutableAsset,
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, assigned.StatusCode);

        // Act
        using var refused = await SendAsync(HttpMethod.Put, path, "source-a", conflicting, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        await AssertImmutableAssetAsync(path, cancellationToken);
    }

    private async Task AssertImmutableAssetAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var get = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        using var stored = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            "123",
            stored
                .RootElement
                .GetProperty("serials")[0]
                .GetString());

        var seal = stored.RootElement.GetProperty("seal");
        Assert.Equal(
            "X",
            seal
                .GetProperty("code")
                .GetString());

        Assert.False(seal.TryGetProperty("stamp", out _));
    }

    [Fact]
    public async Task PatchImmutableList_RemoveWhileEmpty_Succeeds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateCustomAssetAsync(LabeledImmutableAsset, cancellationToken);

        // Act
        using var clearEmpty = await PatchAssetAsync(path, """{"op":"remove","path":"serials"}""", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, clearEmpty.StatusCode);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public async Task PatchImmutableList_FirstAssignment_StoresTheValues(
        string initialOperation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateCustomAssetAsync(LabeledImmutableAsset, cancellationToken);
        var operation = $$"""{"op":"{{initialOperation}}","path":"serials","value":["A","B"]}""";

        // Act
        using var first = await PatchAssetAsync(path, operation, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertAssignedImmutableListAsync(path, cancellationToken);
    }

    [Fact]
    public async Task PatchImmutableList_AddingAnAlreadyAssignedValue_Succeeds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateAssignedImmutableListAsync(cancellationToken);

        // Act
        using var repeat = await PatchAssetAsync(
            path,
            """{"op":"add","path":"serials","value":""" + """["B"]}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        await AssertAssignedImmutableListAsync(path, cancellationToken);
    }

    [Fact]
    public async Task PatchImmutableSubattribute_EqualValueInAnotherCase_SucceedsAndKeepsTheStoredSpelling()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateAssignedImmutableListAsync(cancellationToken);

        // Act
        using var sameLabel = await PatchAssetAsync(
            path,
            """{"op":"replace","path":"seal.label","value":"alpha"}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, sameLabel.StatusCode);
        await AssertAssignedImmutableListAsync(path, cancellationToken);
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"serials"}""")]
    [InlineData("""{"op":"replace","path":"serials","value":["C"]}""")]
    [InlineData("""{"op":"add","path":"serials","value":["C"]}""")]
    [InlineData("""{"op":"replace","path":"seal.stamp","value":"client"}""")]
    public async Task PatchImmutableData_ChangingAssignedData_ReturnsMutabilityWithoutChange(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateAssignedImmutableListAsync(cancellationToken);

        // Act
        using var refused = await PatchAssetAsync(path, operation, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        await AssertAssignedImmutableListAsync(path, cancellationToken);
    }

    private async Task<string> CreateCustomAssetAsync(
        string body,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "/custom/Assets", "source-a", body, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);

        return "/custom/Assets/"
            + initial
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private async Task<string> CreateAssignedImmutableListAsync(
        CancellationToken cancellationToken
    )
    {
        var path = await CreateCustomAssetAsync(LabeledImmutableAsset, cancellationToken);
        using var first = await PatchAssetAsync(
            path,
            """{"op":"add","path":"serials","value":["A","B"]}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, first.StatusCode);

        return path;
    }

    private Task<HttpResponseMessage> PatchAssetAsync(
        string path,
        string operation,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        path,
        "source-a",
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[""" + operation + "]}",
        cancellationToken);

    private async Task AssertAssignedImmutableListAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var get = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        using var stored = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            ["A", "B"],
            stored
                .RootElement
                .GetProperty("serials")
                .EnumerateArray()
                .Select(e => e.GetString())
                .ToArray());

        Assert.Equal(
            "Alpha",
            stored
                .RootElement
                .GetProperty("seal")
                .GetProperty("label")
                .GetString());

        Assert.False(
            stored
                .RootElement
                .GetProperty("seal")
                .TryGetProperty("stamp", out _));
    }
}
