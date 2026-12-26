using System.Text.Json;
using Doka.Scim.Protocol.Bulk;

namespace Doka.Scim.Protocol.Tests.Bulk;

public sealed partial class ScimBulkTests
{
    private const string DeviceApplicationsSchema = "urn:ietf:params:scim:schemas:extension:endpointAppsExt:2.0:Device";

    private const string DeviceReferencingALaterEndpointApp = $$$$"""
        {"method":"PUT","path":"/Devices/sensor",
        "data":{"{{{{DeviceApplicationsSchema}}}}":{"applications":[{"value":"bulkId:app"}]}}},
        {"method":"POST","path":"/EndpointApps","bulkId":"app","data":{}}
        """;

    private const string PrimitiveSelectorBeforeTheCreate = """
        {"method":"PATCH","path":"/Items/i","data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"remove","path":"links[value eq \"bulkId:u\"]"}]}},
        {"method":"POST","path":"/Users","bulkId":"u","data":{}}
        """;

    private const string MemberReferenceSelectorBeforeTheCreate = """
        {"method":"PATCH","path":"/Groups/team","data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"remove","path":"members[$ref eq \"bulkId:u\"]"}]}},
        {"method":"POST","path":"/Users","bulkId":"u","data":{}}
        """;

    private static readonly ScimResourceTypeDefinition[] s_deviceTypes =
        [ScimDeviceResourceTypes.Device, ScimDeviceResourceTypes.EndpointApp];

    [Fact]
    public void PlanAsyncAcceptance_ReferenceNextToIgnoredNestingAtTheDepthLimit_ResolvesItAndKeepsTheNesting()
    {
        // Arrange
        var request = ScimBulkRequest.Parse(IgnoredNestingMessage(), maxDepth: 74);

        // Act
        var deferred = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.Equal(deferred[0].SubjectId, FirstMemberValue(deferred[1].Command));
        Assert.Equal(
            s_ignoredNesting,
            Assert
                .NotNull(deferred[1].Command.Data)
                .GetProperty("ignored")
                .GetRawText());
    }

    [Fact]
    public void PlanAsyncAcceptance_QualifiedManagerMembersInAPathlessPatch_ResolvesIdAndLocationButNoOtherText()
    {
        // Arrange
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var request = Parse(
            $$$"""
            {"method":"PATCH","path":"/Users/employee",
            "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","value":{"{{{enterprise}}}:manager.value":"bulkId:supervisor",
             "{{{enterprise}}}:manager.$ref":"bulkId:supervisor",
             "{{{enterprise}}}:department":"bulkId:supervisor"}}]}},
            {"method":"POST","path":"/Users","bulkId":"supervisor",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"manager"}}
            """);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.All(plan, part => Assert.Null(part.Failure));
        Assert.Contains(1, plan[0].Dependencies);
        Assert.True(plan[1].ExecutionOrder < plan[0].ExecutionOrder);
        var manager = plan[1].SubjectId;
        var values = Assert
            .NotNull(plan[0].Command.Data)
            .GetProperty("Operations")[0]
            .GetProperty("value");

        Assert.Equal(
            manager,
            values
                .GetProperty(enterprise + ":manager.value")
                .GetString());

        Assert.Equal(
            s_root + "/Users/" + manager,
            values
                .GetProperty(enterprise + ":manager.$ref")
                .GetString());

        Assert.Equal(
            "bulkId:supervisor",
            values
                .GetProperty(enterprise + ":department")
                .GetString());
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default, "manager", "invalidPath")]
    [InlineData(ScimCompatibilityProfile.Okta, "manager", "invalidPath")]
    [InlineData(
        ScimCompatibilityProfile.Default,
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager",
        null)]
    [InlineData(
        ScimCompatibilityProfile.Okta,
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager",
        null)]
    public void PlanAsyncAcceptance_EntraManagerIdentifierOutsideTheProfile_NamesNoDependency(
        ScimCompatibilityProfile profile,
        string path,
        string? failure
    )
    {
        // Arrange
        var request = ManagerIdentifierBeforeItsCreate(path)
            .WithProfile(profile);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.Equal(failure, plan[0].Failure?.ScimType);
        Assert.Empty(plan[0].Dependencies);
        Assert.True(plan[0].ExecutionOrder < plan[1].ExecutionOrder);
        Assert.DoesNotContain(
            plan[1].SubjectId,
            plan[0]
                .Command
                .Data
                ?.GetRawText()
            ?? string.Empty,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("manager")]
    [InlineData("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:manager")]
    public void PlanAsyncAcceptance_EntraManagerIdentifier_WaitsForTheCreateAndTakesItsIdentifier(
        string path
    )
    {
        // Arrange
        var request = ManagerIdentifierBeforeItsCreate(path)
            .WithProfile(ScimCompatibilityProfile.Entra);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.All(plan, static part => Assert.Null(part.Failure));
        Assert.Contains(1, plan[0].Dependencies);
        Assert.Equal(
            plan[1].SubjectId,
            Assert
                .NotNull(plan[0].Command.Data)
                .GetProperty("Operations")[0]
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public void PlanAsyncAcceptance_ExtensionReferences_ResolvesOnlyWritableChildrenOfTheRegisteredSchemaId()
    {
        // Arrange
        const string custom = "urn:example:directory";
        var routing = new ScimAttributeDefinition(
            "routing",
            ScimAttributeType.Complex,
            subAttributes:
            [
                new ScimAttributeDefinition("owner", ScimAttributeType.Reference, referenceTypes: ["User"]),
                new ScimAttributeDefinition(
                    "computed",
                    ScimAttributeType.Reference,
                    mutability: ScimMutability.ReadOnly,
                    referenceTypes: ["User"]),
            ]);

        var user = new ScimResourceTypeDefinition(
            "User",
            "/Users",
            ScimIdentitySchemas.User,
            [
                new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, false),
                new ScimSchemaExtension(new ScimSchemaDefinition(custom, "Directory", [routing]), false),
            ]);

        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var request = Parse(
            $$$$$"""
            {"method":"PUT","path":"/Users/employee","data":{
              "{{{{{enterprise}}}}}":{"manager":{"value":"bulkId:m"}},
              "urn:example:DIRECTORY":{"routing":{"owner":"bulkId:unknown"}},
              "{{{{{custom}}}}}":{"routing":{"owner":"bulkId:o","computed":"bulkId:missing"}}}},
            {"method":"POST","path":"/Users","bulkId":"m","data":{}},
            {"method":"POST","path":"/Users","bulkId":"o","data":{}}
            """);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, [user], s_root),
            exactMatch: false);

        // Assert
        Assert.All(plan, item => Assert.Null(item.Failure));
        Assert.Equal(
            [1, 2],
            plan[0]
                .Dependencies
                .Order()
                .ToArray());

        var data = Assert.NotNull(plan[0].Command.Data);
        Assert.Equal(
            plan[1].SubjectId,
            data
                .GetProperty(enterprise)
                .GetProperty("manager")
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            s_root + "/Users/" + plan[2].SubjectId,
            data
                .GetProperty(custom)
                .GetProperty("routing")
                .GetProperty("owner")
                .GetString());
    }

    [Fact]
    public void PlanAsyncAcceptance_DeviceApplicationValueNamingALaterEndpointApp_DependsOnItAndResolvesTheValue()
    {
        // Arrange
        var request = Parse(DeviceReferencingALaterEndpointApp);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_deviceTypes, s_root),
            exactMatch: false);

        // Assert
        Assert.Equal(1, Assert.Single(plan[0].Dependencies));
        Assert.Equal(plan[1].SubjectId, FirstApplication(plan[0].Command));
    }

    [Fact]
    public void PlanAsyncAcceptance_PrimitiveSelectorOverAReferenceList_DependsOnTheCreateAndRewritesTheSelector()
    {
        // Arrange
        var types = LinkTypes(true);
        var request = Parse(PrimitiveSelectorBeforeTheCreate);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, types, s_root),
            exactMatch: false);

        // Assert
        Assert.Contains(1, plan[0].Dependencies);
        Assert.Equal(
            "links[value eq " + JsonSerializer.Serialize(s_root + "/Users/" + plan[1].SubjectId) + "]",
            FirstOperationPath(plan[0].Command));
    }

    [Fact]
    public void PlanAsyncAcceptance_PrimitiveSelectorOverATextList_HasNoDependencyAndKeepsTheSelector()
    {
        // Arrange
        var types = LinkTypes(false);
        var request = Parse(PrimitiveSelectorBeforeTheCreate);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, types, s_root),
            exactMatch: false);

        // Assert
        Assert.DoesNotContain(1, plan[0].Dependencies);
        Assert.Equal(
            "links[value eq " + JsonSerializer.Serialize("bulkId:u") + "]",
            FirstOperationPath(plan[0].Command));
    }

    [Fact]
    public void PlanAsyncAcceptance_MemberReferenceSelectorNamingALaterCreate_DependsOnTheCreate()
    {
        // Arrange
        var request = Parse(MemberReferenceSelectorBeforeTheCreate);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.Equal(1, Assert.Single(plan[0].Dependencies));
    }

    private static string? FirstApplication(
        ScimBulkCommand command
    ) => Assert
        .NotNull(command.Data)
        .GetProperty(DeviceApplicationsSchema)
        .GetProperty("applications")[0]
        .GetProperty("value")
        .GetString();

    private static ScimResourceTypeDefinition[] LinkTypes(
        bool resourceReference
    )
    {
        var field = resourceReference
            ? new ScimAttributeDefinition(
                "links",
                ScimAttributeType.Reference,
                multiValued: true,
                referenceTypes: ["User"])
            : new ScimAttributeDefinition("links", ScimAttributeType.Text, multiValued: true);

        var target = new ScimResourceTypeDefinition(
            "Item",
            "/Items",
            new ScimSchemaDefinition("urn:example:item", "Item", [field]));

        return [target, ScimIdentityResourceTypes.User];
    }

    private static ScimBulkRequest ManagerIdentifierBeforeItsCreate(
        string path
    ) => Parse(
        $$"""
        {"method":"PATCH","path":"/Users/employee",
        "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"Add","path":"{{path}}","value":"bulkId:boss"}]} },
        {"method":"POST","path":"/Users","bulkId":"boss",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"boss"} }
        """);
}
