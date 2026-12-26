using Doka.Scim.Protocol.Search;

namespace Doka.EntityFrameworkCore.Scim.Tests.Queries;

public sealed class ScimPasswordSearchDiagnosticsTests
{
    [Fact]
    public void FindMissingPasswordSearchPrerequisites_SearchWithoutAdmission_ReportsAdmissionAndIndex()
    {
        // Arrange
        using var db = new ScimSearchContext(new DbContextOptionsBuilder<ScimSearchContext>().Options);
        var ordinary = new EfScimIdentitySearch<ScimSearchContext>(db, new ScimUserNamePreparation());

        // Act
        var missing = ordinary
            .FindMissingPasswordSearchPrerequisites()
            .ToArray();

        // Assert
        Assert.Equal(
            [
                ScimPasswordSearchPrerequisite.CandidateAdmission,
                ScimPasswordSearchPrerequisite.ConfidentialComparisonIndex,
            ],
            missing);
    }

    [Fact]
    public void
        FindMissingPasswordSearchPrerequisites_SearchWithAdmission_ReportsOnlyTheIndexWithoutCallingTheAdmission()
    {
        // Arrange
        using var db = new ScimSearchContext(new DbContextOptionsBuilder<ScimSearchContext>().Options);
        var coordinated = new EfScimIdentitySearch<ScimSearchContext>(
            db,
            new ScimUserNamePreparation(),
            null,
            new UnexpectedAdmission());

        // Act
        var missing = coordinated
            .FindMissingPasswordSearchPrerequisites()
            .ToArray();

        // Assert
        Assert.Equal([ScimPasswordSearchPrerequisite.ConfidentialComparisonIndex], missing);
    }

    private sealed class UnexpectedAdmission : IScimPasswordCandidateAdmission
    {
        public Task AdmitLocalAsync(
            ScimProvisioningScope scope,
            int occurrences,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Diagnosis invoked candidate admission.");
    }
}
