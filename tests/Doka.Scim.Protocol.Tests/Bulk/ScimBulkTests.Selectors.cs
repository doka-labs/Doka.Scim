using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Bulk;

public sealed partial class ScimBulkTests
{
    [Fact]
    public async Task ExecuteAsync_PrimitiveSelectorOverAReferenceList_DispatchesTheCreatedLocationInTheSelector()
    {
        // Arrange
        var request = Parse(PrimitiveSelectorBeforeTheCreate);
        var dispatched = new Dispatched(IssuedUser);

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            LinkTypes(true),
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var patch = Assert.Single(dispatched.Commands, command => command.Method == "PATCH");
        Assert.Equal(
            "links[value eq " + JsonSerializer.Serialize(s_root + "/Users/issued") + "]",
            FirstOperationPath(patch));

        Assert.Equal(
            "204",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                    exactMatch: false)["status"]);
    }

    [Fact]
    public async Task ExecuteAsync_PrimitiveSelectorOverATextList_DispatchesTheSelectorUnchanged()
    {
        // Arrange
        var request = Parse(PrimitiveSelectorBeforeTheCreate);
        var dispatched = new Dispatched(IssuedUser);

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            LinkTypes(false),
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var patch = Assert.Single(dispatched.Commands, command => command.Method == "PATCH");
        Assert.Equal("links[value eq " + JsonSerializer.Serialize("bulkId:u") + "]", FirstOperationPath(patch));
        Assert.Equal(
            "204",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                    exactMatch: false)["status"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PatchApply_DispatchedPrimitiveSelector_RemovesTheSelectedValueAndKeepsTheOther(
        bool resourceReference
    )
    {
        // Arrange
        var types = LinkTypes(resourceReference);
        var target = types[0];
        var body = await DispatchedPatchBodyAsync(
            Parse(PrimitiveSelectorBeforeTheCreate),
            types,
            TestContext.Current.CancellationToken);

        var operations = ScimPatchParser.Parse(body, target);
        var selected = resourceReference
            ? s_root + "/Users/issued"
            : "bulkId:u";

        var other = s_root + "/Users/other";
        var current = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { target.BaseSchema.Id },
                links = new[] { selected, other },
            });

        // Act
        var result = ScimPatchApplicator.Apply(
            current,
            target,
            operations,
            new ScimFilterEvaluator(serviceBase: new Uri(s_root + "/"), referenceTypes: types));

        // Assert
        Assert.Equal(
            other,
            Assert
                .Single(
                    result
                        .Resource
                        .GetProperty("links")
                        .EnumerateArray())
                .GetString());
    }

    [Fact]
    public void PatchParse_StandaloneMemberReferenceSelectorNamingABulkId_ThrowsInvalidFilter()
    {
        // Arrange
        var standalone = ("""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""u8
            + """{"op":"remove","path":"members[$ref eq \"bulkId:u\"]"}]}"""u8).ToArray();

        // Act
        var error = Record.Exception(() => ScimPatchParser.Parse(standalone, ScimIdentityResourceTypes.Group));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidFilter", rejection.ScimType);
    }

    [Fact]
    public async Task ExecuteAsync_MemberReferenceSelectorNamingALaterCreate_RunsTheCreateBeforeThePatch()
    {
        // Arrange
        var request = Parse(MemberReferenceSelectorBeforeTheCreate);
        var dispatched = new Dispatched(IssuedUser);

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["POST", "PATCH"], dispatched.Commands.Select(command => command.Method));
        Assert.Equal(
            "204",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(response["Operations"], exactMatch: false)[0],
                    exactMatch: false)["status"]);
    }

    [Fact]
    public async Task PatchApply_DispatchedMemberReferenceSelector_RemovesTheCreatedMemberAndKeepsTheOther()
    {
        // Arrange
        var body = await DispatchedPatchBodyAsync(
            Parse(MemberReferenceSelectorBeforeTheCreate),
            s_types,
            TestContext.Current.CancellationToken);

        var operations = ScimPatchParser.Parse(body, ScimIdentityResourceTypes.Group);
        using var members = JsonDocument.Parse(
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Team",
            "members":[{"value":"issued","$ref":"https://example.test/scim/Users/issued"},
            {"value":"other","$ref":"https://example.test/scim/Users/other"}]}
            """);

        // Act
        var result = ScimPatchApplicator.Apply(
            members.RootElement,
            ScimIdentityResourceTypes.Group,
            operations,
            new ScimFilterEvaluator(serviceBase: new Uri(s_root + "/"), referenceTypes: s_types));

        // Assert
        Assert.Equal(
            "other",
            Assert
                .Single(
                    result
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task ExecuteAsync_SelectorWithABulkIdInTextAndInTheMemberValue_RewritesOnlyTheMemberValue()
    {
        // Arrange
        var req = Parse(
            """
            {"method":"POST","path":"/Users","bulkId":"u","data":{}},
            {"method":"PATCH","path":"/Groups/g","data":{"Operations":[{"op":"remove",
            "path":"members[type eq \"bulkId:u\" or value eq \"bulkId:u\"]"}]}}
            """);

        var dispatched = new Dispatched(command => new ScimBulkOutcome(
            command.Method == "POST"
                ? 201
                : 204,
            "https://example.test/scim/Users/new-id",
            "new-id",
            null,
            null));

        // Act
        var result = await ScimBulkExecutor.ExecuteAsync(
            req,
            s_types,
            s_root,
            dispatched.RunAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var patch = Assert.Single(dispatched.Commands, command => command.Method == "PATCH");
        Assert.Equal("members[type eq \"bulkId:u\" or value eq \"new-id\"]", FirstOperationPath(patch));
        Assert.Equal(
            "204",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(result["Operations"], exactMatch: false)[1],
                    exactMatch: false)["status"]);
    }

    private static async Task<byte[]> DispatchedPatchBodyAsync(
        ScimBulkRequest request,
        ScimResourceTypeDefinition[] types,
        CancellationToken cancellationToken
    )
    {
        byte[]? body = null;
        await ScimBulkExecutor.ExecuteAsync(
            request,
            types,
            s_root,
            (command, _) =>
            {
                if (command.Method == "PATCH")
                {
                    body = Encoding.UTF8.GetBytes(
                        Assert
                            .NotNull(command.Data)
                            .GetRawText());
                }

                return Task.FromResult(IssuedUser(command));
            },
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: cancellationToken);

        return body ?? throw new InvalidOperationException("The bulk request dispatched no PATCH.");
    }
}
