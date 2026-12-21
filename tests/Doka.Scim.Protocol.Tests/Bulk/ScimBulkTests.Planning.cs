using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Bulk;

public sealed partial class ScimBulkTests
{
    private const string MountedPrefix = "https://example.test:8443/tenants/a%3Fb/scim/v2";

    private const string GroupReferencingALaterUser = """
        {"method":"POST","path":"/Groups","bulkId":"g","data":{"members":[{"$ref":"bulkId:u"}]}},
        {"method":"POST","path":"/Users","bulkId":"u","data":{}}
        """;

    private const string CycleWithExternalProducer = """
        {"method":"POST","path":"/Groups","bulkId":"a","data":{"members":[{"value":"bulkId:b"},
        {"value":"bulkId:peer"}]}},
        {"method":"DELETE","path":"/Groups/bulkId:b"},
        {"method":"POST","path":"/Groups","bulkId":"b","data":{"members":[{"value":"bulkId:a"}]}},
        {"method":"POST","path":"/Users","bulkId":"peer","data":{}}
        """;

    private const string UnknownSubjectAfterACreate = """
        {"method":"POST","path":"/Users","bulkId":"known","data":{}},
        {"method":"DELETE","path":"/Users/bulkId:missing"}
        """;

    private const string ReadOnlyGroupsOnPostAndPut = """
        {"method":"POST","path":"/Users","bulkId":"new","data":{"userName":"first","groups":[{"value":"bulkId:new"}]}},
        {"method":"PUT","path":"/Users/existing","data":{"userName":"second","groups":[{"$ref":"bulkId:missing"}]}}
        """;

    [Theory]
    [InlineData("https://example.test/scim?source=a")]
    [InlineData("https://example.test/scim?")]
    [InlineData("https://example.test/scim#fragment")]
    [InlineData("https://user@example.test/scim")]
    [InlineData("https://@example.test/scim")]
    [InlineData("https://name:fixture@example.test/scim")]
    [InlineData("ftp://example.test/scim")]
    [InlineData("/scim")]
    public void PlanAsyncAcceptance_InvalidServiceBase_ThrowsArgumentExceptionNamingServiceBase(
        string address
    )
    {
        // Arrange
        var request = Parse("""{"method":"DELETE","path":"/Users/a"}""");
        var serviceBase = new Uri(address, UriKind.RelativeOrAbsolute);

        // Act
        var error = Record.Exception(() => ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, serviceBase));

        // Assert
        var rejection = Assert.IsType<ArgumentException>(error);
        Assert.Equal("serviceBase", rejection.ParamName);
    }

    [Theory]
    [InlineData("https://example.test:8443/tenants/a%3Fb/scim/v2")]
    [InlineData("https://example.test:8443/tenants/a%3Fb/scim/v2/")]
    public void PlanAsyncAcceptance_MountedServicePath_ResolvesTheReferenceUnderTheMountedPath(
        string address
    )
    {
        // Arrange
        var serviceBase = new Uri(address);
        var request = Parse(GroupReferencingALaterUser);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, serviceBase),
            exactMatch: false);

        // Assert
        Assert.All(plan, part => Assert.Null(part.Failure));
        var member = Assert
            .NotNull(plan[0].Command.Data)
            .GetProperty("members")[0];

        Assert.Equal(
            MountedPrefix + "/Users/" + Uri.EscapeDataString(plan[1].SubjectId),
            member
                .GetProperty("$ref")
                .GetString());
    }

    [Fact]
    public void PlanAsyncAcceptance_EscapedCustomEndpoint_ResolvesTheReferenceToTheCanonicalResourceUri()
    {
        // Arrange
        var request = Parse(
            """
            {"method":"POST","path":"/Groups","bulkId":"g","data":{"members":[{"$ref":"bulkId:u"}]}},
            {"method":"POST","path":"/Staff","bulkId":"u","data":{}}
            """);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, StaffTypes(), s_root),
            exactMatch: false);

        // Assert
        var member = Assert
            .NotNull(plan[0].Command.Data)
            .GetProperty("members")[0];

        Assert.Equal(
            "https://example.test/scim/Staff/" + plan[1].SubjectId,
            member
                .GetProperty("$ref")
                .GetString());
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("a[b]")]
    [InlineData("a|b")]
    [InlineData("m\u00fc%2%34")]
    public void PlanAsyncAcceptance_TargetSegmentWithInvalidPathSyntax_ReturnsNull(
        string segment
    )
    {
        // Arrange
        var request = Parse($$"""{"method":"DELETE","path":"/Users/{{segment}}"}""");

        // Act
        var plan = ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root);

        // Assert
        Assert.Null(plan);
    }

    [Fact]
    public void PlanAsyncAcceptance_MalformedEscapeInTheCollectionSegment_ReturnsNull()
    {
        // Arrange
        var badCreate = Parse("""{"method":"POST","path":"/%2%34","bulkId":"new","data":{}}""");

        // Act
        var plan = ScimBulkExecutor.PlanAsyncAcceptance(badCreate, [BadgeType()], s_root);

        // Assert
        Assert.Null(plan);
    }

    [Theory]
    [InlineData("a%20b", "a b")]
    [InlineData("a%5Bb%5D", "a[b]")]
    [InlineData("a%252Fb", "a%2Fb")]
    [InlineData("m%C3%BC", "m\u00fc")]
    [InlineData("m\u00fc", "m\u00fc")]
    [InlineData("a:@!$&'()*+,;=", "a:@!$&'()*+,;=")]
    public void PlanAsyncAcceptance_ValidTargetSegment_ReservesTheDecodedSubject(
        string wire,
        string subject
    )
    {
        // Arrange
        var request = Parse($$"""{"method":"DELETE","path":"/Users/{{wire}}"}""");

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        var entry = Assert.Single(plan);
        Assert.Equal(subject, entry.SubjectId);
        Assert.Null(entry.Failure);
    }

    [Fact]
    public void PlanAsyncAcceptance_EscapedCollectionSegment_PlansBothOperationsWithTheDecodedSubject()
    {
        // Arrange
        var request = Parse(
            """
            {"method":"POST","path":"/%55sers","bulkId":"new","data":{}},
            {"method":"DELETE","path":"/%55sers/a%252Fb"}
            """);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.Null(plan[0].Failure);
        Assert.Null(plan[1].Failure);
        Assert.Equal("a%2Fb", plan[1].SubjectId);
    }

    [Fact]
    public void PlanAsyncAcceptance_EscapedSlashInTheCollectionSegment_ReturnsNull()
    {
        // Arrange
        var unknown = Parse("""{"method":"POST","path":"/Groups%2Fchild","bulkId":"wrong","data":{}}""");

        // Act
        var plan = ScimBulkExecutor.PlanAsyncAcceptance(unknown, s_types, s_root);

        // Assert
        Assert.Null(plan);
    }

    [Fact]
    public void PlanAsyncAcceptance_FailOnErrorsBeyondTheIntegerRange_PlansEveryPartWithAThresholdAboveTheCount()
    {
        // Arrange
        var bytes = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
            "failOnErrors":123456789012345678901234567890,
             "Operations":[{"method":"DELETE","path":"/Users/a"},{"method":"DELETE","path":"/Users/b"}]}
            """u8.ToArray();

        var request = ScimBulkRequest.Parse(bytes);

        // Act
        var parts = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.Equal(2, parts.Count);
        Assert.All(parts, part => Assert.True(part.FailOnErrors >= parts.Count));
    }

    [Fact]
    public void PlanAsyncAcceptance_SubjectWithAnUnknownBulkId_ReturnsNullWithoutConsultingTheAllocator()
    {
        // Arrange
        var request = WithThrowingAllocator(Parse(UnknownSubjectAfterACreate));

        // Act
        var plan = ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root);

        // Assert
        Assert.Null(plan);
    }

    [Fact]
    public void PlanAsyncAcceptance_CycleWithAnExternalProducer_OrdersTheProducerBeforeTheAdjacentCycleParts()
    {
        // Arrange
        var request = Parse(CycleWithExternalProducer);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.All(plan, part => Assert.Equal(part.OriginalIndex, part.Command.OriginalIndex));
        Assert.Equal([0, 2], plan[0].Cycle);
        Assert.Equal([0, 2], plan[2].Cycle);
        Assert.Equal([3], plan[0].Dependencies);
        Assert.Equal([3], plan[2].Dependencies);
        Assert.Empty(plan[1].Cycle);
        Assert.True(plan[3].ExecutionOrder < plan[0].ExecutionOrder);
        Assert.Equal(plan[0].ExecutionOrder + 1, plan[2].ExecutionOrder);
        Assert.True(plan[2].ExecutionOrder < plan[1].ExecutionOrder);
    }

    [Fact]
    public void PlanAsyncAcceptance_CycleWithAnExternalProducer_ResolvesEveryMemberToTheReservedSubject()
    {
        // Arrange
        var request = Parse(CycleWithExternalProducer);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.Equal(
            plan[2].SubjectId,
            Assert
                .NotNull(plan[0].Command.Data)
                .GetProperty("members")[0]
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            plan[3].SubjectId,
            Assert
                .NotNull(plan[0].Command.Data)
                .GetProperty("members")[1]
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            plan[0].SubjectId,
            Assert
                .NotNull(plan[2].Command.Data)
                .GetProperty("members")[0]
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public void PlanAsyncAcceptance_CycleWithAnExternalProducer_ReturnsListsThatRejectReplacement()
    {
        // Arrange
        var request = Parse(CycleWithExternalProducer);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root),
            exactMatch: false);

        // Assert
        Assert.True(RejectsReplacement(plan, plan[1]));
        Assert.True(RejectsReplacement(plan[0].Cycle, 1));
        Assert.True(RejectsReplacement(plan[0].Dependencies, 1));
        Assert.True(RejectsReplacement(plan[1].Dependencies, 0));
    }

    [Fact]
    public void PlanAsyncAcceptance_ReadOnlyGroupsOnPostAndPut_PlansBothPartsWithoutDependencies()
    {
        // Arrange
        var request = Parse(ReadOnlyGroupsOnPostAndPut);

        // Act
        var plan = ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, s_root);

        // Assert
        Assert.NotNull(plan);
        Assert.All(
            plan,
            item =>
            {
                Assert.Null(item.Failure);
                Assert.Empty(item.Dependencies);
            });
    }

    private static ScimResourceTypeDefinition[] StaffTypes() =>
    [
        new("User", "/%53taff", ScimIdentitySchemas.User), ScimIdentityResourceTypes.Group,
    ];

    private static ScimBulkRequest WithThrowingAllocator(
        ScimBulkRequest request
    ) => request.WithInventory(
        new ScimResourceIdAllocator((_, _, _) => throw new InvalidOperationException()),
        "tenant",
        "source");

    // WHY: A list that is not an IList<T> offers no replacement at all; one that is must refuse it.
    private static bool RejectsReplacement<T>(
        IReadOnlyList<T> items,
        T replacement
    )
    {
        if (items is not IList<T> list)
        {
            return true;
        }

        var error = Record.Exception(() => list[0] = replacement);

        return error?.GetType() == typeof(NotSupportedException);
    }
}
