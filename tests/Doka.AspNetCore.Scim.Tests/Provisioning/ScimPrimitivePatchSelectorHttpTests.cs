namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimPrimitivePatchSelectorHttpTests
{
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";
    private const string PathDetail = "The PATCH path is invalid for this resource type.";
    private const string NoTargetDetail = "No current value matches the PATCH selector.";
    private const string AssignmentDetail = "The operation contains an invalid or ambiguous assignment.";
    private const string SchemaDetail = "The resource does not satisfy its schema.";
    private const string MutabilityDetail = "The operation cannot modify the selected attribute.";
    private const string SearchPathDetail = "The search path is unavailable for this resource type.";
    private const string StoredBadge = """{"schemas":["urn:example:badge"],"tags":["a","z","a"],"label":"kept"}""";

    private static readonly ScimResourceTypeDefinition s_badge = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [
                new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true),
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
            ]));

    [Theory]
    [InlineData("""{"op":"replace","path":"label[value eq \"kept\"]","value":"b"}""")]
    [InlineData("""{"op":"add","path":"label[value eq \"kept\"]","value":"b"}""")]
    [InlineData("""{"op":"remove","path":"label[value eq \"kept\"]"}""")]
    public async Task PatchBadge_SelectorOverASingleValuedAttribute_Returns400InvalidPathWithoutEffect(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, before) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Badges/" + id,
            cancellationToken,
            Patch(operation));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Badges/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        AssertError(error, "invalidPath", PathDetail);
        Assert.Equal(before, after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"label[value eq \"kept\"]","value":"b"}""")]
    [InlineData("""{"op":"remove","path":"label[value eq \"kept\"]"}""")]
    public async Task PostBulk_PatchSelectingFromASingleValuedAttribute_Returns400InvalidPathForItWithoutEffect(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, before) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var part = await BulkPatchAsync(host, id, operation, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Badges/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            "400",
            part
                .GetProperty("status")
                .GetString());

        AssertError(part.GetProperty("response"), "invalidPath", PathDetail);
        Assert.False(part.TryGetProperty("version", out _));
        Assert.Equal(before, after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"tags","value":["n"]}""", """["n"]""")]
    [InlineData("""{"op":"add","path":"tags","value":["n"]}""", """["a","z","a","n"]""")]
    [InlineData("""{"op":"remove","path":"tags"}""", null)]
    public async Task PatchBadge_WholeSimpleList_AppliesTheOperation(
        string operation,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);

        // Act
        var (patchStatus, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Badges/" + id,
            cancellationToken,
            Patch(operation));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Badges/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(expected, Tags(after));
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]","value":"b"}""", """["b","z","b"]""")]
    [InlineData("""{"op":"add","path":"tags[value eq \"a\"]","value":"b"}""", """["b","z","b"]""")]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]","value":"z"}""", """["z","z","z"]""")]
    [InlineData("""{"op":"replace","path":"tags[value eq \"z\"]","value":"a"}""", """["a","a","a"]""")]
    [InlineData("""{"op":"remove","path":"tags[value eq \"a\"]"}""", """["z"]""")]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]","value":null}""", """["z"]""")]
    [InlineData("""{"op":"remove","path":"tags[value eq \"a\" or value eq \"z\"]"}""", null)]
    [InlineData("""{"op":"remove","path":"tags[value pr]"}""", null)]
    public async Task PatchBadge_SelectorOverASimpleList_ChangesEveryMatchingValueAndNoOther(
        string operation,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var (answerStatus, answer) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Badges/" + id,
            cancellationToken,
            Patch(operation));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Badges/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answerStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(expected, Tags(answer));
        Assert.Equal(expected, Tags(after));
        Assert.Equal(
            "kept",
            after
                .GetProperty("label")
                .GetString());

        Assert.Equal(journal + 1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]","value":"b"}""", """["b","z","b"]""")]
    [InlineData("""{"op":"remove","path":"tags[value eq \"a\"]"}""", """["z"]""")]
    [InlineData("""{"op":"remove","path":"tags[value pr]"}""", null)]
    public async Task PostBulk_PatchSelectingFromASimpleList_ChangesEveryMatchingValueAndNoOther(
        string operation,
        string? expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, _) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var part = await BulkPatchAsync(host, id, operation, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Badges/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            "200",
            part
                .GetProperty("status")
                .GetString());

        Assert.Equal(expected, Tags(after));
        Assert.Equal(journal + 1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("""{"op":"add","path":"tags[value eq \"none\"]","value":"b"}""", "noTarget", NoTargetDetail)]
    [InlineData("""{"op":"replace","path":"tags[value eq \"none\"]","value":"b"}""", "noTarget", NoTargetDetail)]
    [InlineData("""{"op":"replace","path":"tags[value eq \"none\"]","value":null}""", "noTarget", NoTargetDetail)]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]"}""", "invalidValue", AssignmentDetail)]
    [InlineData(
        """{"op":"add","path":"tags[value eq \"a\"]","value":{"value":"b"}}""",
        "invalidValue",
        AssignmentDetail)]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]","value":[]}""", "invalidValue", AssignmentDetail)]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]","value":["b"]}""", "invalidValue", AssignmentDetail)]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]","value":3}""", "invalidValue", AssignmentDetail)]
    [InlineData(
        """{"op":"replace","path":"schemas[value eq \"urn:example:badge\"]","value":"urn:example:other"}""",
        "invalidValue",
        SchemaDetail)]
    [InlineData("""{"op":"remove","path":"schemas[value eq \"urn:example:badge\"]"}""", "mutability", MutabilityDetail)]
    public async Task PatchBadge_UnfitSelectedChange_Returns400WithoutEffect(
        string operation,
        string scimType,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, before) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Badges/" + id,
            cancellationToken,
            Patch(operation));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Badges/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        AssertError(error, scimType, detail);
        Assert.Equal(before, after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("""{"op":"add","path":"tags[value eq \"none\"]","value":"b"}""", "noTarget", NoTargetDetail)]
    [InlineData("""{"op":"replace","path":"tags[value eq \"a\"]","value":[]}""", "invalidValue", AssignmentDetail)]
    public async Task PostBulk_UnfitSelectedChange_Returns400ForItWithoutEffect(
        string operation,
        string scimType,
        string detail
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, before) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var part = await BulkPatchAsync(host, id, operation, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Badges/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            "400",
            part
                .GetProperty("status")
                .GetString());

        AssertError(part.GetProperty("response"), scimType, detail);
        Assert.Equal(before, after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"tags[value eq \"none\"]"}""")]
    [InlineData("""{"op":"remove","path":"tags[value eq null]"}""")]
    [InlineData("""{"op":"remove","path":"tags[not (value pr)]"}""")]
    [InlineData("""{"op":"replace","path":"tags[value eq \"z\"]","value":"z"}""")]
    public async Task PatchBadge_SelectedChangeWithoutEffect_SucceedsAndStoresNothing(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var (id, before) = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var (answerStatus, answer) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Badges/" + id,
            cancellationToken,
            Patch(operation));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Badges/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answerStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal("""["a","z","a"]""", Tags(answer));
        Assert.Equal(before, after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData("tags[value eq \"a\"]")]
    [InlineData("value eq \"a\"")]
    [InlineData("tags.value eq \"a\"")]
    public async Task GetBadges_FilterNamingTheElementOfASimpleList_Returns400InvalidFilter(
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        await CreateAsync(host, cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Badges?filter=" + Uri.EscapeDataString(filter),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        AssertError(error, "invalidFilter", SearchPathDetail);
    }

    [Theory]
    [InlineData("tags eq \"a\"", 1)]
    [InlineData("tags eq \"none\"", 0)]
    public async Task GetBadges_FilterComparingASimpleListAsAWhole_ReturnsTheBadgesHoldingTheValue(
        string filter,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        await CreateAsync(host, cancellationToken);

        // Act
        var (foundStatus, found) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Badges?filter=" + Uri.EscapeDataString(filter),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, foundStatus);
        Assert.Equal(
            expected,
            found
                .GetProperty("totalResults")
                .GetInt32());
    }
}
