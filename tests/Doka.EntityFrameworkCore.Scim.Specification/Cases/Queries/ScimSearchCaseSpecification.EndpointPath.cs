namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RelativeLocation_FindsTheStaffWithItsAbsoluteLocation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var path = await EndpointLab.StartAsync(lab);

        // Act
        var page = await lab.FindAsync(path.RelativeLocation);

        // Assert
        Assert.Equal(
            path.StaffId,
            Assert.Single(page.Resources)
                .Id);

        Assert.Equal(
            path.StaffLocation,
            Assert
                .Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource
                .GetProperty("meta")
                .GetProperty("location")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_RelativeLocationWithoutReadingLocations_Returns403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var path = await EndpointLab.StartAsync(lab);

        // Act
        var error = await Record.ExceptionAsync(() => lab.FindAsync(
            path.RelativeLocation with { CanReadField = (_, field) => field != "meta.location" }));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("meta.location", "Staff:People/", "staff")]
    [DatabaseLines("members.$ref", "Staff:People/", "department")]
    [DatabaseLines("meta.location", "People/", "")]
    [DatabaseLines("members.$ref", "People/", "")]
    public async Task SearchAsync_AbsoluteStaffLocation_FindsTheStaffOrTheDepartmentThatReferencesIt(
        int databaseLevel,
        int efLevel,
        string field,
        string collection,
        string expected
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var path = await EndpointLab.StartAsync(lab);

        // Act
        var page = await lab.FindAsync(path.ByLocation(field, collection));

        // Assert
        var ids = path.IdsOf(expected);
        Assert.Equal(
            ids,
            page
                .Resources
                .Select(row => row.Id)
                .ToArray());

        Assert.Equal(ids.Length, page.TotalResults);
    }

    /// <summary>
    /// A staff member of a collection whose endpoint contains a colon and a department that references it absolutely.
    /// </summary>
    private sealed class EndpointLab
    {
        private readonly SearchLab _lab;

        private EndpointLab(
            SearchLab lab
        )
        {
            _lab = lab;
        }

        internal string StaffId { get; private set; } = string.Empty;

        private string DepartmentId { get; set; } = string.Empty;

        internal string StaffLocation
            => ScimSearchCaseValues.EndpointLab.Scope.ServiceBase?.AbsoluteUri + "Staff:People/" + StaffId;

        internal ScimIdentitySearchRequest RelativeLocation
            => MembershipLab.Request(
                    ScimSearchCaseValues.EndpointLab.Scope,
                    ScimSearchCaseValues.MembershipLab.StaffType) with
                {
                    Filter = Parse("meta.location eq " + JsonSerializer.Serialize("./Staff:People/" + StaffId)),
                };

        internal static async Task<EndpointLab> StartAsync(
            SearchLab lab
        )
        {
            var endpoint = new EndpointLab(lab);
            var staffInput = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimSearchCaseValues.MembershipLab.StaffType.BaseSchema.Id },
                    userName = "real-staff-member",
                });

            var staff = await lab.Store.CreateAsync(
                ScimSearchCaseValues.EndpointLab.Scope,
                ScimSearchCaseValues.MembershipLab.StaffType,
                ScimResourceInputValidator.Parse(staffInput, ScimSearchCaseValues.MembershipLab.StaffType),
                lab.Token);

            endpoint.StaffId = MembershipLab.IdOf(staff);
            await endpoint.CreateDepartmentAsync();

            return endpoint;
        }

        internal string[] IdsOf(
            string role
        ) => new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["staff"] = [StaffId],
            ["department"] = [DepartmentId],
            [""] = [],
        }[role];

        internal ScimIdentitySearchRequest ByLocation(
            string field,
            string collection
        ) => MembershipLab.Request(
                ScimSearchCaseValues.EndpointLab.Scope,
                new Dictionary<string, ScimResourceTypeDefinition>(StringComparer.Ordinal)
                {
                    ["meta.location"] = ScimSearchCaseValues.MembershipLab.StaffType,
                    ["members.$ref"] = ScimIdentityResourceTypes.Group,
                }[field]) with
            {
                Filter = Parse(
                    field
                    + " eq "
                    + JsonSerializer.Serialize(
                        ScimSearchCaseValues.EndpointLab.Scope.ServiceBase?.AbsoluteUri + collection + StaffId)),
                SortBy = field,
            };

        private async Task CreateDepartmentAsync()
        {
            var groupType = ScimIdentityResourceTypes.Group;
            var departmentInput = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { groupType.BaseSchema.Id },
                    displayName = "Department",
                    members = new[]
                    {
                        new Dictionary<string, string>
                        {
                            ["value"] = StaffId,
                            ["$ref"] = StaffLocation,
                        },
                    },
                });

            var department = await _lab.Store.CreateAsync(
                ScimSearchCaseValues.EndpointLab.Scope,
                groupType,
                ScimResourceInputValidator.Parse(departmentInput, groupType),
                _lab.Token);

            DepartmentId = MembershipLab.IdOf(department);
        }
    }
}
