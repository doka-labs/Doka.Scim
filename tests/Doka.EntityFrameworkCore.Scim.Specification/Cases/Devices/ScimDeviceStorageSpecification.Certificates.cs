using System.Security.Cryptography.X509Certificates;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceStorageSpecification<TServer>
{
    private const string SubjectName = "certificateInfo.subjectName";

    [Theory]
    [DatabaseLines("eq \"PLANT.example\"")]
    [DatabaseLines("sw \"PLANT\"")]
    [DatabaseLines("co \"ANT.EX\"")]
    public async Task SearchAsync_SubjectNameInAnotherCase_FindsEveryMatchingApp(
        int databaseLevel,
        int efLevel,
        string comparison
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var upper = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("Plant.Example"));
        var lower = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("plant.example"));
        await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("zulu.example"));

        // Act
        var page = await lab.SearchAsync(ScimDeviceStorageLab.EndpointApp, SubjectName + " " + comparison);

        // Assert
        Assert.Equal(2, page.TotalResults);
        Assert.Equal(
            Sorted(upper, lower),
            Sorted(
                page
                    .Resources
                    .Select(row => row.Id)
                    .ToArray()));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SubjectNameWithAccentsInAnotherCase_FindsTheApp(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(
            ScimDeviceStorageLab.EndpointApp,
            AppWithSubject("CN=\u00c4rzte M\u00fcnchen"));

        // Act
        var found = await lab.FindAsync(
            ScimDeviceStorageLab.EndpointApp,
            SubjectName + " eq \"cn=\u00e4RZTE M\u00dcNCHEN\"");

        // Assert
        Assert.Equal([app], found);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_SortedBySubjectNamesThatDifferOnlyInCase_PagesEveryAppOnceInOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var zulu = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("zulu.example"));
        var upper = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("Plant.Example"));
        var lower = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("plant.example"));

        // Act
        var walked = await lab.WalkAsync(ScimDeviceStorageLab.EndpointApp, SubjectName);

        // Assert
        Assert.Equal(3, walked.Length);
        Assert.Equal(Sorted(upper, lower), Sorted(walked[0], walked[1]));
        Assert.Equal(zulu, walked[2]);
    }

    [Theory]
    [DatabaseLines("sw \"CN=\"")]
    [DatabaseLines("co \"John,O=\"")]
    [DatabaseLines("co \"Smith\\\\, \"")]
    public async Task SearchAsync_FragmentOfADistinguishedName_ComparesItAsText(
        int databaseLevel,
        int efLevel,
        string comparison
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject(@"CN=Smith\\, John,O=Plant"));

        // Act
        var found = await lab.FindAsync(ScimDeviceStorageLab.EndpointApp, SubjectName + " " + comparison);

        // Assert
        Assert.Equal([app], found);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_TwoEscapedSpellingsOfOneName_FindsOnlyTheQueriedSpelling(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject(@"CN=Smith\\, John"));
        var hexadecimal = await lab.ArrangeAsync(
            ScimDeviceStorageLab.EndpointApp,
            AppWithSubject(@"CN=Smith\\2C John"));

        // Act
        var found = await lab.FindAsync(ScimDeviceStorageLab.EndpointApp, SubjectName + @" eq ""cn=smith\\2c john""");

        // Assert
        Assert.Equal([hexadecimal], found);
        Assert.Equal(
            @"CN=Smith\2C John",
            SubjectOf(await lab.ReadAsync(ScimDeviceStorageLab.EndpointApp, hexadecimal)));
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_EquivalentNameWithOtherSpacing_FindsNoApp(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("CN=Plant,O=Works"));

        // Act
        var found = await lab.FindAsync(ScimDeviceStorageLab.EndpointApp, SubjectName + " eq \"CN=Plant, O=Works\"");

        // Assert
        Assert.Empty(found);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_CertificateInfoWithAnotherSubject_StoresOneObjectWithBothMembers(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var anchor = NewAnchor(lab);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("plant.example"));

        // Act
        await lab.ReplaceAsync(
            ScimDeviceStorageLab.EndpointApp,
            app,
            AppWithSubject("CN=Plant+OU=West,O=Works", anchor));

        // Assert
        var info = (await lab.ReadAsync(ScimDeviceStorageLab.EndpointApp, app)).Resource.GetProperty("certificateInfo");

        Assert.Equal(JsonValueKind.Object, info.ValueKind);
        Assert.Equal(
            ("CN=Plant+OU=West,O=Works", anchor),
            (info
                .GetProperty("subjectName")
                .GetString(), info
                .GetProperty("rootCA")
                .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_SubjectChangeBesideARefusedOperation_KeepsTheStoredSubject(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        var app = await lab.ArrangeAsync(ScimDeviceStorageLab.EndpointApp, AppWithSubject("plant.example"));
        var before = await lab.ReadAsync(ScimDeviceStorageLab.EndpointApp, app);

        // Act
        var failure = await Record.ExceptionAsync(() => lab.PatchAsync(
            ScimDeviceStorageLab.EndpointApp,
            app,
            """
            {"op":"replace","path":"certificateInfo.subjectName","value":"next.example"},
            {"op":"remove","path":"applicationName"}
            """));

        // Assert
        Assert.IsType<ScimProtocolException>(failure);
        var after = await lab.ReadAsync(ScimDeviceStorageLab.EndpointApp, app);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal("plant.example", SubjectOf(after));
        Assert.Empty(await lab.FindAsync(ScimDeviceStorageLab.EndpointApp, SubjectName + " eq \"next.example\""));
    }

    private static string? SubjectOf(
        ScimResourceSnapshot app
    ) => app
        .Resource
        .GetProperty("certificateInfo")
        .GetProperty("subjectName")
        .GetString();

    /// <summary>Builds an app body; the subject is given in its JSON spelling.</summary>
    private static string AppWithSubject(
        string subject,
        string? anchor = null
    ) => $$$"""
        {"schemas":["{{{ScimSchemaUris.EndpointApp}}}"],"applicationName":"Collector","applicationType":"telemetry",
         "certificateInfo":{"subjectName":"{{{subject}}}"{{{Root(anchor)}}} } }
        """;

    private static string Root(
        string? anchor
    ) => anchor is null
        ? ""
        : ",\"rootCA\":\"" + anchor + "\"";

    /// <summary>Creates a root certificate that the host agreement allows.</summary>
    private static string NewAnchor(
        ScimDeviceStorageLab lab
    )
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Root", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        var now = DateTimeOffset.UtcNow;
        using var root = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        lab.Trust.Anchors.Add(root.GetCertHashString(HashAlgorithmName.SHA256));

        return Convert.ToBase64String(root.RawData);
    }
}
