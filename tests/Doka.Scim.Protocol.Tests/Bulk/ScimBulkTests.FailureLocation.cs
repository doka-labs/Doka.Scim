using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Doka.Scim.Protocol.Bulk;

namespace Doka.Scim.Protocol.Tests.Bulk;

public sealed partial class ScimBulkTests
{
    [Theory]
    [InlineData("DELETE", "/Unknown/a")]
    [InlineData("PUT", "/Unknown/a")]
    [InlineData("PATCH", "/Unknown/a")]
    public async Task ExecuteAsync_FailedOperationOnAnUnknownEndpoint_ReportsTheAddressedEndpointAsLocation(
        string method,
        string path
    )
    {
        // Arrange
        var request = Parse($$"""{"method":"{{method}}","path":"{{path}}"}""");

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            UnexpectedDispatchAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var result = Assert.IsType<JsonObject>(
            Assert
                .IsType<JsonArray>(response["Operations"])[0]);

        Assert.StartsWith("4", (string?)result["status"], StringComparison.Ordinal);
        Assert.Equal("https://example.test/scim/Unknown/a", (string?)result["location"]);
    }

    [Fact]
    public async Task ExecuteAsync_FailedDeleteOfAnUnresolvedBulkId_ReportsTheAddressedEndpointAsLocation()
    {
        // Arrange
        var request = Parse("""{"method":"DELETE","path":"/Users/bulkId:missing"}""");

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            UnexpectedDispatchAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var result = Assert.IsType<JsonObject>(
            Assert
                .IsType<JsonArray>(response["Operations"])[0]);

        Assert.StartsWith("4", (string?)result["status"], StringComparison.Ordinal);
        Assert.Equal("https://example.test/scim/Users/bulkId:missing", (string?)result["location"]);
    }

    [Fact]
    public async Task ExecuteAsync_FailedPostOnAnUnknownEndpoint_ReportsNoLocation()
    {
        // Arrange
        var request = Parse("""{"method":"POST","path":"/Unknown","bulkId":"a","data":{"schemas":["urn:x"]}}""");

        // Act
        var response = await ScimBulkExecutor.ExecuteAsync(
            request,
            s_types,
            s_root,
            UnexpectedDispatchAsync,
            includeSuccessResponses: true,
            filterLimits: null,
            execution: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var result = Assert.IsType<JsonObject>(
            Assert
                .IsType<JsonArray>(response["Operations"])[0]);

        Assert.Equal("404", (string?)result["status"]);
        Assert.False(result.ContainsKey("location"));
    }

    [Fact]
    public void Parse_BulkRequestUrnWithADifferentCaseInPrefixAndNamespace_IsAccepted()
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes(
            """{"schemas":["URN:IETF:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"DELETE","path":"/Users/a"}]}""");

        // Act
        var request = ScimBulkRequest.Parse(body);

        // Assert
        Assert.Single(request.Entries);
    }

    [Fact]
    public void Parse_BulkRequestUrnWithADifferentCaseInTheNamespaceSpecificString_IsRejected()
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:bulkrequest"],"Operations":["""
            + """{"method":"DELETE","path":"/Users/a"}]}""");

        // Act
        var failure = Record.Exception(() => ScimBulkRequest.Parse(body));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }
}
