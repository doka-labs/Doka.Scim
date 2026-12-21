namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    public static TheoryData<string, string, string, string[]> DuplicateAgreementForTheSubjectRows => new()
    {
        { "/Users", "200", "selected", ["alias-v1 POST /Bulk 1"] },
        { "/Groups", "400", "original", [] },
    };

    [Theory]
    [MemberData(nameof(DuplicateAgreementForTheSubjectRows))]
    public async Task PostBulk_DuplicateAgreementForTheSubject_UsesTheAuthorizedResourceType(
        string endpoint,
        string status,
        string displayName,
        string[] uses
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder =>
                {
                    builder.Services.AddSingleton<IScimClientAgreementAuthority>(_authority);
                    builder.Services.AddSingleton(
                        new ScimDuplicateAgreement(
                            "tenant",
                            "source",
                            "original",
                            "POST",
                            "/Bulk",
                            "alias-v1",
                            new Dictionary<string, ScimDuplicateChoice>
                            {
                                ["/Operations/*/data/PUT" + endpoint + "/displayName"] = ScimDuplicateChoice.Last,
                            }));
                },
            },
            cancellationToken);

        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alias-test","displayName":"original"}
            """,
            cancellationToken);

        if (created.StatusCode != HttpStatusCode.Created)
        {
            throw new InvalidOperationException("The arranged user was not created.");
        }

        _authority.AliasSubject = (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();

        // Act
        using var bulk = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"PUT","path":"/Me","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
            "userName":"alias-test","DisplayName":"discarded","displayName":"selected"}}]}
            """,
            cancellationToken);

        var response = await ReadAsync(bulk, cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, "Users/" + _authority.AliasSubject, cancellationToken);
        var user = await ReadAsync(read, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        Assert.Equal(
            status,
            response
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            displayName,
            user
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(uses, _authority.DuplicateUses.ToArray());
    }
}
