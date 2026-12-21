namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private static readonly string s_enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PostBulk_EmployeeWithAManager_ReportsTheManagerDisplayName(
        bool reference,
        bool unrelated
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var (manager, _) = await ArrangeManagerAsync(host, unrelated, cancellationToken);

        // Act
        using var employee = await host.PostAsync(EmployeeCreate(reference, manager), cancellationToken);
        var document = employee
            .Operations[0]
            .GetProperty("response");

        // Assert
        Assert.Equal(HttpStatusCode.OK, employee.Status);
        Assert.Equal(
            "Before",
            document
                .GetProperty(s_enterprise)
                .GetProperty("manager")
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [InlineData(false, false, "Before")]
    [InlineData(false, true, "After")]
    [InlineData(true, false, "Before")]
    [InlineData(true, true, "After")]
    public async Task PostBulk_ManagerRenameWithEmployeePatch_AppliesBothInRequestOrderWithoutALease(
        bool reference,
        bool managerFirst,
        string expectedManagerName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var (manager, patched) = await ArrangeManagerAsync(host, false, cancellationToken);
        var employee = await ArrangeEmployeeAsync(host, reference, manager, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            RenameAndEmployeePatch(patched, ResourceId(employee), null, managerFirst),
            cancellationToken);

        var rows = result.Operations;
        var attempts = host.Isolation.Attempts;
        var reported = rows[managerFirst
            ? 1
            : 0];

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(0, attempts);
        Assert.All(rows.EnumerateArray(), row => Assert.Equal("200", Text(row, "status")));
        Assert.Equal(
            expectedManagerName,
            reported
                .GetProperty("response")
                .GetProperty(s_enterprise)
                .GetProperty("manager")
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GetUser_AfterManagerRenameWithEmployeePatch_HasTheReportedVersionOnlyWhenTheEmployeeRanLast(
        bool reference,
        bool managerFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var (manager, patched) = await ArrangeManagerAsync(host, false, cancellationToken);
        var employee = await ArrangeEmployeeAsync(host, reference, manager, cancellationToken);
        var employeeId = ResourceId(employee);
        using var result = await host.ArrangeStatusesAsync(
            RenameAndEmployeePatch(patched, employeeId, null, managerFirst),
            s_updatedTwice,
            cancellationToken);

        var reported = result
            .RootElement
            .GetProperty("Operations")[managerFirst
                ? 1
                : 0];

        // Act
        using var latest = await host.Client.GetAsync(
            new Uri("Users/" + employeeId, UriKind.Relative),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, latest.StatusCode);
        Assert.Equal(managerFirst, latest.Headers.ETag?.ToString() == Text(reported, "version"));
    }

    [Fact]
    public async Task PostBulk_UnrelatedRenameWithEmployeePatch_RunsBothUnderALeaseAndKeepsTheManagerName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var (manager, patched) = await ArrangeManagerAsync(host, true, cancellationToken);
        var employee = await ArrangeEmployeeAsync(host, true, manager, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            RenameAndEmployeePatch(patched, ResourceId(employee), null, true),
            cancellationToken);

        var rows = result.Operations;
        var attempts = host.Isolation.Attempts;

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, attempts);
        Assert.All(rows.EnumerateArray(), row => Assert.Equal("200", Text(row, "status")));
        Assert.Equal(
            "Before",
            rows[1]
                .GetProperty("response")
                .GetProperty(s_enterprise)
                .GetProperty("manager")
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task GetUser_AfterUnrelatedRenameWithEmployeePatch_HasTheReportedVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var (manager, patched) = await ArrangeManagerAsync(host, true, cancellationToken);
        var employee = await ArrangeEmployeeAsync(host, true, manager, cancellationToken);
        var employeeId = ResourceId(employee);
        using var result = await host.ArrangeStatusesAsync(
            RenameAndEmployeePatch(patched, employeeId, null, true),
            s_updatedTwice,
            cancellationToken);

        var reported = result
            .RootElement
            .GetProperty("Operations")[1];

        // Act
        using var latest = await host.Client.GetAsync(
            new Uri("Users/" + employeeId, UriKind.Relative),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, latest.StatusCode);
        Assert.Equal(Text(reported, "version"), latest.Headers.ETag?.ToString());
    }

    [Fact]
    public async Task PostBulk_ManagerRenameBeforeAGuardedEmployeePatch_Returns412ForTheEmployee()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowDisplayName = true;
        var (manager, patched) = await ArrangeManagerAsync(host, false, cancellationToken);
        var employee = await ArrangeEmployeeAsync(host, false, manager, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            RenameAndEmployeePatch(patched, ResourceId(employee), Text(employee, "version"), true),
            cancellationToken);

        var rows = result.Operations;
        var attempts = host.Isolation.Attempts;

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(0, attempts);
        Assert.Equal("200", Text(rows[0], "status"));
        Assert.Equal("412", Text(rows[1], "status"));
    }

    private static async Task<(string Manager, string Patched)> ArrangeManagerAsync(
        BulkHost host,
        bool unrelated,
        CancellationToken cancellationToken
    )
    {
        using var created = await host.ArrangeAsync(
            """
            {"method":"POST","path":"/Users","bulkId":"boss",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"boss","displayName":"Before"}}
            """,
            cancellationToken);

        var manager = ResourceId(
            created
                .RootElement
                .GetProperty("Operations")[0]);

        if (!unrelated)
        {
            return (manager, manager);
        }

        using var third = await host.ArrangeAsync(
            """
            {"method":"POST","path":"/Users","bulkId":"third",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"third"}}
            """,
            cancellationToken);

        return (manager, ResourceId(
            third
                .RootElement
                .GetProperty("Operations")[0]));
    }

    private static string EmployeeCreate(
        bool reference,
        string manager
    )
    {
        var data = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id, s_enterprise },
            ["userName"] = "employee",
            [s_enterprise] = new
            {
                manager = new Dictionary<string, string>
                {
                    [reference
                        ? "$ref"
                        : "value"] = reference
                        ? "Users/" + manager
                        : manager,
                },
            },
        };

        return JsonSerializer.Serialize(
            new
            {
                method = "POST",
                path = "/Users",
                bulkId = "employee",
                data,
            });
    }

    private static async Task<JsonElement> ArrangeEmployeeAsync(
        BulkHost host,
        bool reference,
        string manager,
        CancellationToken cancellationToken
    )
    {
        using var employee = await host.ArrangeAsync(EmployeeCreate(reference, manager), cancellationToken);

        return employee
            .RootElement
            .GetProperty("Operations")[0]
            .Clone();
    }

    private static string RenameAndEmployeePatch(
        string patchedId,
        string employeeId,
        string? employeeVersion,
        bool managerFirst
    )
    {
        var bossPatch = SerializedDisplayNamePatch(patchedId, "After", null);
        var employeePatch = SerializedDisplayNamePatch(employeeId, "Employee", employeeVersion);

        return managerFirst
            ? bossPatch + "," + employeePatch
            : employeePatch + "," + bossPatch;
    }

    private static string SerializedDisplayNamePatch(
        string id,
        string name,
        string? version
    )
    {
        var part = new Dictionary<string, object>
        {
            ["method"] = "PATCH",
            ["path"] = "/Users/" + id,
            ["data"] = new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "displayName",
                        value = name,
                    },
                },
            },
        };

        if (version is not null)
        {
            part["version"] = version;
        }

        return JsonSerializer.Serialize(part);
    }
}
