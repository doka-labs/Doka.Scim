namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EnterpriseExtension = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";

    private const string DeactivatePatchBody =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"active","value":false}]}""";

    public static TheoryData<string, string[]> ManagerReferenceHiddenButDisplayGrantedRows => new()
    {
        { "cache", ["displayName=Team Manager"] },
        { "cache-no-store", [] },
    };

    [Theory]
    [MemberData(nameof(ManagerReferenceHiddenButDisplayGrantedRows))]
    public async Task SearchUsers_ManagerReferenceHiddenButDisplayGranted_ShowsOnlyTheGrantedDisplayName(
        string actor,
        string[] managerFields
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        const string boss = """{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"boss","displayName":"Team Manager"}""";

        using var created = await SendAsync(HttpMethod.Post, "Users", "cache", boss, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var bossDoc = await ReadAsync(created, cancellationToken);
        var managerId = Assert.IsType<string>(
            bossDoc
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        foreach (var login in new[] { "staff-alice", "staff-bob" })
        {
            var body = JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { ScimIdentitySchemas.User.Id, enterprise },
                    ["userName"] = login,
                    [enterprise] = new
                    {
                        manager = new Dictionary<string, string>
                        {
                            ["value"] = managerId,
                            ["$ref"] = "Users/" + managerId,
                        },
                        department = "Team",
                    },
                });

            using var employee = await SendAsync(HttpMethod.Post, "Users", "cache", body, cancellationToken);
            RequireOutcome(HttpStatusCode.Created, employee.StatusCode);
        }

        var grants = App.Services.GetRequiredService<Access>();
        grants.HideManagerReferences = true;
        grants.HiddenManagerId = managerId;
        var path = "Users?startIndex=1&filter=" + Uri.EscapeDataString("userName sw \"staff-\"");

        // Act
        using var page = await SendAsync(HttpMethod.Get, path, actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        using var result = await ReadAsync(page, cancellationToken);
        var employees = result.RootElement.GetProperty("Resources");
        Assert.Equal(2, employees.GetArrayLength());
        foreach (var fields in employees
            .EnumerateArray()
            .Select(entry => entry.GetProperty(enterprise)))
        {
            Assert.Equal(
                "Team",
                fields
                    .GetProperty("department")
                    .GetString());

            var manager = fields.TryGetProperty("manager", out var shown)
                ? shown
                    .EnumerateObject()
                    .ToArray()
                : [];

            Assert.Equal(
                managerFields,
                manager
                    .Select(item => item.Name + "=" + item.Value.GetString())
                    .ToArray());
        }
    }

    [Fact]
    public async Task GetUser_ManagerReference_ReturnsTheManagerDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);

        // Act
        using var initial = await SendAsync(HttpMethod.Get, staff.EmployeePath, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        using var initialDoc = await ReadAsync(initial, cancellationToken);
        Assert.Equal("First Manager", ReadManagerDisplayName(initialDoc.RootElement));
    }

    [Fact]
    public async Task SearchUsers_ManagerReference_ReturnsTheDisplayNameUnderTheResourceVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        var firstTag = await staff.ReadTagAsync(cancellationToken);

        // Act
        using var listing = await SendAsync(
            HttpMethod.Get,
            "Users?startIndex=1&filter=" + Uri.EscapeDataString("userName eq \"employee\""),
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listing.StatusCode);
        using var listed = await ReadAsync(listing, cancellationToken);
        var listedEmployee = Assert.Single(
            listed
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal("First Manager", ReadManagerDisplayName(listedEmployee));
        Assert.Equal(
            firstTag.ToString(),
            listedEmployee
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Fact]
    public async Task HeadUser_ManagerReference_ReturnsTheSameValidatorWithoutBody()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        var firstTag = await staff.ReadTagAsync(cancellationToken);

        // Act
        using var head = await SendAsync(HttpMethod.Head, staff.EmployeePath, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(firstTag, head.Headers.ETag);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Fact]
    public async Task GetUser_SelectingManagerDisplayName_ReturnsItWithoutTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        var field = Uri.EscapeDataString(EnterpriseExtension + ":manager.displayName");

        // Act
        using var selected = await SendAsync(
            HttpMethod.Get,
            staff.EmployeePath + "?attributes=" + field,
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
        using var selectedDoc = await ReadAsync(selected, cancellationToken);
        var selectedManager = ReadManager(selectedDoc.RootElement);
        Assert.Equal(
            "First Manager",
            selectedManager
                .GetProperty("displayName")
                .GetString());

        Assert.False(selectedManager.TryGetProperty("value", out _));
    }

    [Fact]
    public async Task GetUser_ExcludingManagerDisplayName_ReturnsTheValueWithoutTheDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        var field = Uri.EscapeDataString(EnterpriseExtension + ":manager.displayName");

        // Act
        using var excluded = await SendAsync(
            HttpMethod.Get,
            staff.EmployeePath + "?excludedAttributes=" + field,
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, excluded.StatusCode);
        using var excludedDoc = await ReadAsync(excluded, cancellationToken);
        AssertManagerWithoutDisplayName(excludedDoc.RootElement, staff.ManagerId);
    }

    [Fact]
    public async Task GetUser_ManagerHiddenFromTheCaller_ReturnsTheValueWithoutTheDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        App.Services.GetRequiredService<Access>()
            .HiddenManagerId = staff.ManagerId;

        // Act
        using var restricted = await SendAsync(HttpMethod.Get, staff.EmployeePath, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, restricted.StatusCode);
        using var restrictedDoc = await ReadAsync(restricted, cancellationToken);
        AssertManagerWithoutDisplayName(restrictedDoc.RootElement, staff.ManagerId);
    }

    [Fact]
    public async Task GetUser_ManagerGrantRevokedDuringTheRead_Returns503WithoutTheDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        var rights = App.Services.GetRequiredService<Access>();
        var employeeReads = 0;
        rights.BeforeReadGrant = resourceId =>
        {
            if (staff.EmployeePath == "Users/" + resourceId
                && ++employeeReads == 2)
            {
                rights.HiddenManagerId = staff.ManagerId;
            }
        };

        // Act
        using var revoked = await SendAsync(HttpMethod.Get, staff.EmployeePath, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, revoked.StatusCode);
        Assert.DoesNotContain(
            "First Manager",
            await revoked.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetUser_ManagerOfAnotherTenant_ReturnsTheValueWithoutTheDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        using var foreign = await SendAsync(
            HttpMethod.Post,
            "Users",
            "tenant-b",
            staff.EmployeeBody,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, foreign.StatusCode);
        using var foreignEmployee = await ReadAsync(foreign, cancellationToken);
        var foreignPath = "Users/"
            + foreignEmployee
                .RootElement
                .GetProperty("id")
                .GetString();

        // Act
        using var isolated = await SendAsync(HttpMethod.Get, foreignPath, "tenant-b", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, isolated.StatusCode);
        using var isolatedDoc = await ReadAsync(isolated, cancellationToken);
        AssertManagerWithoutDisplayName(isolatedDoc.RootElement, staff.ManagerId);
    }

    [Fact]
    public async Task GetUser_StaleValidatorAfterManagerRename_ReturnsTheNewDisplayNameUnderANewValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        var firstTag = await staff.ReadTagAsync(cancellationToken);
        await staff.RenameManagerAsync(cancellationToken);

        // Act
        using var updated = await SendConditionalAsync(
            HttpMethod.Get,
            staff.EmployeePath,
            "cache",
            null,
            null,
            firstTag,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var updatedDoc = await ReadAsync(updated, cancellationToken);
        Assert.Equal("Second Manager", ReadManagerDisplayName(updatedDoc.RootElement));
        Assert.NotEqual(firstTag, Assert.IsType<EntityTagHeaderValue>(updated.Headers.ETag));
    }

    [Fact]
    public async Task PatchUser_IfMatchValidatorFromBeforeManagerRename_ReturnsPreconditionFailed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        var firstTag = await staff.ReadTagAsync(cancellationToken);
        await staff.RenameManagerAsync(cancellationToken);

        // Act
        using var stale = await SendConditionalAsync(
            HttpMethod.Patch,
            staff.EmployeePath,
            "cache",
            DeactivatePatchBody,
            firstTag,
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task PatchUser_IfMatchValidatorAfterManagerRename_Succeeds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        await staff.RenameManagerAsync(cancellationToken);
        var currentTag = await staff.ReadTagAsync(cancellationToken);

        // Act
        using var fresh = await SendConditionalAsync(
            HttpMethod.Patch,
            staff.EmployeePath,
            "cache",
            DeactivatePatchBody,
            currentTag,
            null,
            cancellationToken);

        // Assert
        Assert.True(fresh.IsSuccessStatusCode);
    }

    [Fact]
    public async Task GetUser_ManagerDeleted_ReturnsTheDanglingValueWithoutTheDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var staff = await ManagedEmployee.CreateAsync(this, cancellationToken);
        using var deleted = await SendAsync(HttpMethod.Delete, "Users/" + staff.ManagerId, "cache", cancellationToken);
        RequireOutcome(HttpStatusCode.NoContent, deleted.StatusCode);

        // Act
        using var remaining = await SendAsync(HttpMethod.Get, staff.EmployeePath, "cache", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, remaining.StatusCode);
        using var remainingDoc = await ReadAsync(remaining, cancellationToken);
        AssertManagerWithoutDisplayName(remainingDoc.RootElement, staff.ManagerId);
    }

    private static JsonElement ReadManager(
        JsonElement user
    ) => user
        .GetProperty(EnterpriseExtension)
        .GetProperty("manager");

    private static string? ReadManagerDisplayName(
        JsonElement user
    ) => ReadManager(user)
        .GetProperty("displayName")
        .GetString();

    private static void AssertManagerWithoutDisplayName(
        JsonElement user,
        string managerId
    )
    {
        var manager = ReadManager(user);
        Assert.Equal(
            managerId,
            manager
                .GetProperty("value")
                .GetString());

        Assert.False(manager.TryGetProperty("displayName", out _));
    }

    // WHY: The employee references a manager whose display name the provider derives at read time, so every read
    // depends on the manager's current name and the caller's grants.
    private sealed class ManagedEmployee
    {
        private readonly ScimIdentityJourneyTests _journey;

        private ManagedEmployee(
            ScimIdentityJourneyTests journey,
            string managerId,
            string employeeBody,
            string employeePath
        )
        {
            _journey = journey;
            ManagerId = managerId;
            EmployeeBody = employeeBody;
            EmployeePath = employeePath;
        }

        internal string ManagerId { get; }
        internal string EmployeeBody { get; }
        internal string EmployeePath { get; }

        internal static async Task<ManagedEmployee> CreateAsync(
            ScimIdentityJourneyTests journey,
            CancellationToken cancellationToken
        )
        {
            const string supervisor = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:"""
                + """User"],"userName":"boss","displayName":"First Manager"}""";

            using var created = await journey.SendAsync(
                HttpMethod.Post,
                "Users",
                "cache",
                supervisor,
                cancellationToken);

            RequireOutcome(HttpStatusCode.Created, created.StatusCode);
            using var manager = await ReadAsync(created, cancellationToken);
            var managerId = Assert.IsType<string>(
                manager
                    .RootElement
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);

            var body = JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { ScimIdentitySchemas.User.Id, EnterpriseExtension },
                    ["userName"] = "employee",
                    [EnterpriseExtension] = new { manager = new { value = managerId } },
                });

            using var employee = await journey.SendAsync(HttpMethod.Post, "Users", "cache", body, cancellationToken);
            RequireOutcome(HttpStatusCode.Created, employee.StatusCode);
            using var employeeDoc = await ReadAsync(employee, cancellationToken);

            return new ManagedEmployee(
                journey,
                managerId,
                body,
                "Users/"
                + employeeDoc
                    .RootElement
                    .GetProperty("id")
                    .GetString());
        }

        internal async Task<EntityTagHeaderValue> ReadTagAsync(
            CancellationToken cancellationToken
        )
        {
            using var read = await _journey.SendAsync(HttpMethod.Get, EmployeePath, "cache", cancellationToken);
            RequireOutcome(HttpStatusCode.OK, read.StatusCode);

            return read.Headers.ETag ?? throw new InvalidOperationException("The arranged value is missing.");
        }

        internal async Task RenameManagerAsync(
            CancellationToken cancellationToken
        )
        {
            const string rename = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + """{"op":"replace","path":"displayName","value":"Second Manager"}]}""";

            using var renamed = await _journey.SendAsync(
                HttpMethod.Patch,
                "Users/" + ManagerId,
                "cache",
                rename,
                cancellationToken);

            if (!renamed.IsSuccessStatusCode)
            {
                throw new InvalidOperationException("An arranged precondition does not hold.");
            }
        }
    }
}
