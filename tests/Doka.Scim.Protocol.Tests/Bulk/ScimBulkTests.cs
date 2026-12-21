using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Bulk;

namespace Doka.Scim.Protocol.Tests.Bulk;

public sealed partial class ScimBulkTests
{
    private const string DuplicateUserCreates = """
        {"method":"POST","path":"/Users","bulkId":"a","data":{}},{"method":"POST","path":"/Users","bulkId":"a",
        "data":{}}
        """;

    private const string DuplicateMemberAndSafeDelete = """
        {"method":"POST","path":"/Users","bulkId":"bad","data":{"secret":"never-echo","secret":"never-echo"}},
        {"method":"DELETE","path":"/Users/safe"}
        """;

    private static readonly Uri s_root = new("https://example.test/scim");

    private static readonly ScimResourceTypeDefinition[] s_types =
        [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group];

    private static readonly string s_ignoredNesting = new string('[', 70) + new string(']', 70);

    [Theory]
    [InlineData("}")]
    [InlineData(""","Operations":null}""")]
    [InlineData(""","Operations":{}}""")]
    [InlineData(""","Operations":[]}""")]
    public void Parse_EnvelopeWithoutANonemptyOperationsArray_ThrowsInvalidSyntax(
        string tail
    )
    {
        // Arrange
        const string schema = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"]""";
        var bytes = Encoding.UTF8.GetBytes(schema + tail);

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, failure.Status);
        Assert.Equal("invalidSyntax", failure.ScimType);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("2147483648.0")]
    [InlineData("2147483648e0")]
    [InlineData("null")]
    [InlineData("\"2147483648\"")]
    public void Parse_FailOnErrorsNotANonnegativeJsonInteger_ThrowsBadRequest(
        string threshold
    )
    {
        // Arrange
        var bytes = Encoding.UTF8.GetBytes(
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"failOnErrors":{{{threshold}}},
             "Operations":[{"method":"DELETE","path":"/Users/a"}]}
            """);

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
    }

    [Fact]
    public void Parse_MoreOperationsThanTheOperationLimit_ThrowsPayloadTooLarge()
    {
        // Arrange
        var bytes = Message(DuplicateUserCreates);

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes, 1));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(413, rejection.Status);
    }

    [Fact]
    public void Parse_PayloadOneByteAboveThePayloadLimit_ThrowsPayloadTooLarge()
    {
        // Arrange
        var bytes = Message(DuplicateUserCreates);

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes, maxPayloadBytes: bytes.Length - 1));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(413, rejection.Status);
    }

    [Fact]
    public void Parse_BulkIdProducedByTwoOperations_ThrowsBadRequest()
    {
        // Arrange
        var bytes = Message(DuplicateUserCreates);

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
    }

    [Fact]
    public void Parse_IgnoredNestingOneLevelAboveTheDepthLimit_ThrowsBadRequestWithoutScimType()
    {
        // Arrange
        var bytes = IgnoredNestingMessage();

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes, maxDepth: 73));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Null(rejection.ScimType);
    }

    [Fact]
    public void Parse_EnvelopeDeeperThanTheDepthLimit_ThrowsWithoutScimType()
    {
        // Arrange
        var bytes = Message(DuplicateMemberAndSafeDelete);

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes, maxDepth: 3));

        // Assert
        var depth = Assert.IsType<ScimProtocolException>(error);
        Assert.Null(depth.ScimType);
    }

    [Fact]
    public void Parse_EscapedUnpairedSurrogateInAnIgnoredMemberName_ThrowsInvalidSyntax()
    {
        // Arrange
        var bytes = Message("""{"method":"DELETE","path":"/Users/a","data":{"\ud800":0}}""");

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidSyntax", rejection.ScimType);
    }

    [Fact]
    public void Parse_InvalidUtf8InAnIgnoredMemberName_ThrowsInvalidSyntax()
    {
        // Arrange
        var bytes = Message("""{"method":"DELETE","path":"/Users/a","data":{"!":0}}""");
        bytes[Array.IndexOf(bytes, (byte)'!')] = 0xff;

        // Act
        var error = Record.Exception(() => ScimBulkRequest.Parse(bytes));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidSyntax", rejection.ScimType);
    }

    [Fact]
    public void Parse_LongOperationLocalMemberNameParsedAgain_AllocatesAtMostThreeTimesItsLength()
    {
        // Arrange
        const int length = 128 * 1024;
        var bytes = Message(
            "{\"method\":\"DELETE\",\"path\":\"/Users/a\",\"data\":{\"" + new string('a', length) + "\":0}}");

        // WHY: The first parse pays one-time costs that the measured parse must not include.
        _ = ScimBulkRequest.Parse(bytes);
        var before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        _ = ScimBulkRequest.Parse(bytes);

        // Assert
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.InRange(allocated, 0, 3 * length);
    }

    [Fact]
    public void CreateTargets_EscapedCollectionSegment_ReturnsTheUserType()
    {
        // Arrange
        var request = Parse(
            """
            {"method":"POST","path":"/%55sers","bulkId":"new","data":{}},
            {"method":"DELETE","path":"/%55sers/a%252Fb"}
            """);

        // Act
        var targets = request.CreateTargets(s_types);

        // Assert
        Assert.Same(ScimIdentityResourceTypes.User, Assert.Single(targets));
    }

    [Fact]
    public void CreateTargets_EscapedSlashInTheCollectionSegment_ReturnsNoTarget()
    {
        // Arrange
        var unknown = Parse("""{"method":"POST","path":"/Groups%2Fchild","bulkId":"wrong","data":{}}""");

        // Act
        var targets = unknown.CreateTargets(s_types);

        // Assert
        Assert.Empty(targets);
    }

    [Fact]
    public void CreateTargets_MalformedEscapeInTheCollectionSegment_ReturnsNoTarget()
    {
        // Arrange
        var badCreate = Parse("""{"method":"POST","path":"/%2%34","bulkId":"new","data":{}}""");

        // Act
        var targets = badCreate.CreateTargets([BadgeType()]);

        // Assert
        Assert.Empty(targets);
    }

    private static ScimBulkRequest Parse(
        string operations,
        int? threshold = null
    ) => ScimBulkRequest.Parse(Message(operations, threshold));

    private static byte[] Message(
        string operations,
        int? threshold = null
    ) => Encoding.UTF8.GetBytes(
        "{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:BulkRequest\"],"
        + (threshold.HasValue
            ? "\"failOnErrors\":" + threshold.Value + ","
            : "")
        + "\"Operations\":["
        + operations
        + "]}");

    private static byte[] IgnoredNestingMessage()
    {
        const string prefix = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"POST","path":"/Users","bulkId":"one","data":{}},"""
            + """{"method":"POST","path":"/Groups","bulkId":"two","data":{"members":["""
            + """{"value":"bulkId:one"}],"ignored":""";

        return Encoding.UTF8.GetBytes(prefix + s_ignoredNesting + "}}]}");
    }

    private static ScimResourceTypeDefinition BadgeType() => new(
        "Badge",
        "/%24",
        new ScimSchemaDefinition("urn:example:badge", "Badge", []));

    private static string? FirstMemberValue(
        ScimBulkCommand command
    ) => Assert
        .NotNull(command.Data)
        .GetProperty("members")[0]
        .GetProperty("value")
        .GetString();

    private static string? FirstOperationPath(
        ScimBulkCommand command
    ) => Assert
        .NotNull(command.Data)
        .GetProperty("Operations")[0]
        .GetProperty("path")
        .GetString();

    private static Task<ScimBulkOutcome> UnexpectedDispatchAsync(
        ScimBulkCommand command,
        CancellationToken cancellationToken
    ) => throw new InvalidOperationException("Unexpected dispatch.");

    private static ScimBulkOutcome UnknownResource(
        ScimBulkCommand command
    ) => throw new ScimProtocolException(404, null, "Unknown resource.");

    private static ScimBulkOutcome SafeDeleted(
        ScimBulkCommand command
    ) => new(204, "https://example.test/scim/Users/safe", null, null, null);

    private static ScimBulkOutcome IssuedUser(
        ScimBulkCommand command
    ) => new(
        command.Method == "POST"
            ? 201
            : 204,
        s_root + "/Users/issued",
        "issued",
        null,
        null);

    private sealed class Dispatched
    {
        private readonly Func<ScimBulkCommand, ScimBulkOutcome> _outcome;

        public Dispatched(
            Func<ScimBulkCommand, ScimBulkOutcome> outcome
        )
        {
            _outcome = outcome;
        }

        public List<ScimBulkCommand> Commands { get; } = [];

        public Task<ScimBulkOutcome> RunAsync(
            ScimBulkCommand command,
            CancellationToken cancellationToken
        )
        {
            Commands.Add(command);
            return Task.FromResult(_outcome(command));
        }
    }

    private sealed class ThresholdAdmission : IScimBulkExecution
    {
        internal int Attempts { get; private set; }

        public ValueTask<IAsyncDisposable?> EnterAsync(
            CancellationToken cancellationToken
        )
        {
            Attempts++;
            return ValueTask.FromResult<IAsyncDisposable?>(null);
        }

        public Task EnsureAccessAsync(
            ScimBulkCommand command,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Unexpected access check.");

        public Task<ScimBulkPair?> TryExecutePairAsync(
            ScimBulkCommand first,
            ScimBulkCommand second,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Unexpected parallel dispatch.");
    }
}
