namespace Doka.Scim.Conformance.Tests;

public sealed class TestMethodInventoryTests
{
    [Fact]
    public void RepositoryPath_OfADeterministicSourcePath_IsRelativeToTheRepository()
    {
        // Act
        var path = TestMethodInventory.RepositoryPath("/_/tests/Doka.Scim.Tests/ScimTests.cs");

        // Assert
        Assert.Equal("tests/Doka.Scim.Tests/ScimTests.cs", path);
    }

    [Fact]
    public void RepositoryPath_OfALocalSourcePath_IsRelativeToTheRepository()
    {
        // Arrange
        var document = Path.Combine(ConformanceCatalog.RepositoryRoot, "tests", "Doka.Scim.Tests", "ScimTests.cs");

        // Act
        var path = TestMethodInventory.RepositoryPath(document);

        // Assert
        Assert.Equal("tests/Doka.Scim.Tests/ScimTests.cs", path);
    }
}
