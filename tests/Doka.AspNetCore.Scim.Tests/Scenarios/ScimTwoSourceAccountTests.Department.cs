namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimTwoSourceAccountTests
{
    [Fact]
    public async Task PatchUser_DirectoryClientMovesTheLinkedUserToAnotherDepartment_Returns200AndMapsTheNewDepartment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.BaseLinked, cancellationToken);
        var resource = "Users/" + journey.BaseId;
        await journey.SendAsync(
            "directory-client",
            HttpMethod.Patch,
            resource,
            Journey.DepartmentPatch("Department A"),
            cancellationToken);

        // Act
        var moved = await journey.SendAsync(
            "directory-client",
            HttpMethod.Patch,
            resource,
            Journey.DepartmentPatch("Department B"),
            cancellationToken);

        var local = await journey.LocalAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, moved.Status);
        Assert.Equal(
            "Department B",
            moved
                .Body
                .GetProperty(s_enterprise)
                .GetProperty("department")
                .GetString());

        Assert.Equal("Department B", local.Department);
    }

    [Fact]
    public async Task
        PatchUser_SourceWithoutTheDepartmentMappingChangesItsDepartment_Returns200AndKeepsTheLocalDepartment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await Journey.ArrangeAsync(Stage.CsvLinked, cancellationToken);
        await journey.SendAsync(
            "directory-client",
            HttpMethod.Patch,
            "Users/" + journey.BaseId,
            Journey.DepartmentPatch("Department A"),
            cancellationToken);

        // Act
        var changed = await journey.SendAsync(
            "finance-client",
            HttpMethod.Patch,
            "Users/" + journey.CsvId,
            Journey.DepartmentPatch("Finance Department"),
            cancellationToken);

        var local = await journey.LocalAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.Status);
        Assert.Equal("Department A", local.Department);
    }
}
