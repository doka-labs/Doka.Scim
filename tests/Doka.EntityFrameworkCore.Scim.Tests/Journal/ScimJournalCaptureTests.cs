namespace Doka.EntityFrameworkCore.Scim.Tests.Journal;

public sealed class ScimJournalCaptureTests
{
    private static readonly ScimProvisioningScope s_auditor = new("tenant", "feed", "auditor");

    private static readonly (string Shorter, string Longer, bool Changed)[] s_listSizes =
    [
        ("[{}]", "[{},{}]", false),
        ("[{}]", "[{},{\"value\":null}]", true),
        ("[{\"value\":\"a\"}]", "[{\"value\":\"a\"},{}]", true),
    ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, string> ListSizeChanges { get; } = new(
        s_listSizes.SelectMany(row => new[]
        {
            (row.Shorter, row.Longer, ExpectedPaths(row.Changed)),
            (row.Longer, row.Shorter, ExpectedPaths(row.Changed)),
        }));

    [Theory]
    [MemberData(nameof(ListSizeChanges))]
    public void Read_ListSizeChange_RecordsTheChildPathOnlyWhenAChildHasAProjectedValue(
        string before,
        string after,
        string paths
    )
    {
        // Arrange
        var policy = new ScimJournalPolicy();
        using var first = JsonDocument.Parse("{\"emails\":" + before + "}");
        using var second = JsonDocument.Parse("{\"emails\":" + after + "}");

        // Act
        var history = ScimJournalCapture.Read(
            s_auditor,
            ScimIdentityResourceTypes.User,
            policy,
            first.RootElement,
            second.RootElement,
            []);

        // Assert
        Assert.Equal(paths, history.Paths);
        Assert.Null(history.Values);
    }

    [Fact]
    public void Read_MetadataOnlyCaptureOfALargeList_RecordsOnlyThePaths()
    {
        // Arrange
        var policy = new ScimJournalPolicy();
        using var before = JsonDocument.Parse("{}");
        using var after = LargeEmailList();

        // Act
        var result = ScimJournalCapture.Read(
            s_auditor,
            ScimIdentityResourceTypes.User,
            policy,
            before.RootElement,
            after.RootElement,
            []);

        // Assert
        Assert.Equal("emails emails.value", result.Paths);
        Assert.Null(result.Values);
    }

    [Fact]
    public void Read_MetadataOnlyCaptureOfALargeList_DoesNotMaterializeTheChangedValues()
    {
        // Arrange
        var policy = new ScimJournalPolicy();
        using var before = JsonDocument.Parse("{}");
        using var after = LargeEmailList();

        // WHY: The first capture pays one-time costs (type initialization, caches); only a warm capture is measured.
        ScimJournalCapture.Read(
            s_auditor,
            ScimIdentityResourceTypes.User,
            policy,
            before.RootElement,
            after.RootElement,
            []);

        var start = GC.GetAllocatedBytesForCurrentThread();

        // Act
        ScimJournalCapture.Read(
            s_auditor,
            ScimIdentityResourceTypes.User,
            policy,
            before.RootElement,
            after.RootElement,
            []);

        // Assert
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(allocated < 32768, $"Metadata capture allocated {allocated} bytes.");
    }

    private static string ExpectedPaths(
        bool changed
    ) => changed
        ? "emails emails.value"
        : "emails";

    private static JsonDocument LargeEmailList() => JsonDocument.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                emails = Enumerable
                    .Range(0, 2048)
                    .Select(index => new { value = $"address-{index}@example.test" }),
            }));
}
