using System.Text;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimJsonDuplicateResolutionTests
{
    [Fact]
    public void Resolve_OverBudgetPatchInsideBulk_RemovesNothing()
    {
        // Arrange
        var utf8 = BulkWithOverBudgetPatch();

        // Act
        ResolveBulkWithOverBudgetPatch(utf8, out var removed);

        // Assert
        Assert.Equal(0, removed);
    }

    [Fact]
    public void PlanAsyncAcceptance_OverBudgetPatchInsideResolvedBulk_RetainsItsOwnBudgetFailure()
    {
        // Arrange
        var effective = ResolveBulkWithOverBudgetPatch(BulkWithOverBudgetPatch(), out _);
        var request = ScimBulkRequest.Parse(effective);

        // Act
        var plan = Assert.IsType<IReadOnlyList<ScimAsyncBulkPart>>(
            ScimBulkExecutor.PlanAsyncAcceptance(request, s_types, new Uri("https://example.test/scim")),
            exactMatch: false);

        // Assert
        Assert.Equal("The PATCH operation count exceeds the configured limit.", plan[0].Failure?.Message);
        Assert.Null(plan[1].Failure);
    }

    [Theory]
    [InlineData("""{"label":1,"label":2} trailing""", "/Entries", 0)]
    [InlineData("""{"Operations":[{},{}],"operations":[]} trailing""", "/Bulk", 1)]
    public void Resolve_TrailingContentAfterDuplicates_ThrowsInvalidSyntaxBeforeAnyRemoval(
        string data,
        string endpoint,
        int bound
    )
    {
        // Act
        var error = Fail(data, 64, "POST", endpoint, bound, out var observed);

        // Assert
        Assert.Equal(
            "invalidSyntax",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.Equal(0, observed);
    }

    [Fact]
    public void Resolve_DiscardedBranchExceedingTheDepthLimit_ThrowsWithoutAScimTypeBeforeAnyRemoval()
    {
        // Act
        var error = Fail("""{"label":1,"label":[[[]]]}""", 3, "POST", "/Entries", 0, out var observed);

        // Assert
        Assert.Null(
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);

        Assert.Equal(0, observed);
    }

    [Fact]
    public void Resolve_DuplicateBulkOperationsExceedingTheOriginalLimit_ThrowsPayloadTooLargeBeforeAnyRemoval()
    {
        // Act
        var error = Fail("""{"Operations":[{},{}],"operations":[{},{}]}""", 64, "POST", "/Bulk", 3, out var observed);

        // Assert
        var overLimit = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(413, overLimit.Status);
        Assert.Contains("3 operations", overLimit.Message);
        Assert.Equal(0, observed);
    }

    [Fact]
    public void Resolve_DiscardedPatchOperationsExceedingTheOriginalLimit_ThrowsBadRequestBeforeAnyRemoval()
    {
        // Act
        var error = Fail(
            """{"Operations":[{},{}],"operations":[]}""",
            64,
            "PATCH",
            "/Entries/{id}",
            0,
            out var observed);

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        Assert.Equal(0, observed);
    }

    private static byte[] BulkWithOverBudgetPatch()
    {
        var operations = string.Join(",", Enumerable.Repeat("{}", 101));

        return Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"PATCH","path":"/Entries/42","data":{"Operations":["""
            + operations
            + """],"Operations":[]}},{"method":"DELETE","path":"/Entries/12"}]}""");
    }

    private static ReadOnlyMemory<byte> ResolveBulkWithOverBudgetPatch(
        byte[] utf8,
        out int removed
    )
    {
        var paths = new Dictionary<string, ScimDuplicateChoice>
        {
            ["/Operations/*/data/PATCH/Entries/Operations"] = ScimDuplicateChoice.Last,
        };

        return ScimJsonDuplicateResolution.Resolve(
            utf8,
            64,
            "POST",
            "/Bulk",
            s_types,
            paths,
            2,
            out removed);
    }

    private static Exception? Fail(
        string data,
        int depth,
        string method,
        string endpoint,
        int bound,
        out int observed
    )
    {
        var paths = new Dictionary<string, ScimDuplicateChoice>
        {
            ["/label"] = ScimDuplicateChoice.First,
            ["/Operations"] = ScimDuplicateChoice.Last,
        };

        var removals = 0;
        var error = Record.Exception(() => ScimJsonDuplicateResolution.Resolve(
            Encoding.UTF8.GetBytes(data),
            depth,
            method,
            endpoint,
            s_types,
            paths,
            bound,
            out _,
            _ => removals++,
            1));

        observed = removals;

        return error;
    }
}
