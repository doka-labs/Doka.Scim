using Doka.AspNetCore.Scim.Bulk;
using Doka.AspNetCore.Scim.Search;
using Microsoft.AspNetCore.Routing;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimClientAgreementConflictTests
{
    /// <summary>Entry points whose handlers apply client agreements.</summary>
    private static readonly string[] s_agreementEntryPoints =
    [
        nameof(ScimProviderExtensions.MapScimProvider), nameof(ScimIdentityEndpoints.MapScimIdentities),
        nameof(ScimSearchEndpoints.MapScimSearch), nameof(ScimBulkEndpoints.MapScimBulk),
    ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> AgreementEntryPoints => new(s_agreementEntryPoints);

    public static TheoryData<string, bool> Conflicts()
    {
        var data = new TheoryData<string, bool>();
        foreach (var entryPoint in s_agreementEntryPoints)
        {
            data.Add(entryPoint, true);
            data.Add(entryPoint, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Conflicts))]
    public async Task Map_TwoAgreementsForOneClient_ThrowsNamingTheClient(
        string entryPoint,
        bool memberAgreements
    )
    {
        // Arrange
        await using var app = ScimEntryPoints.BuildHost(builder =>
        {
            if (memberAgreements)
            {
                builder.Services.AddSingleton(MemberAgreement("partner-feed"));
                builder.Services.AddScoped(_ => MemberAgreement("partner-feed"));
            }
            else
            {
                builder.Services.AddSingleton(DuplicateAgreement("partner-feed", "POST"));
                builder.Services.AddScoped(_ => DuplicateAgreement("partner-feed", "POST"));
            }
        });

        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(() => ScimEntryPoints
            .All[entryPoint](routes));

        // Assert
        var conflict = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains(entryPoint, conflict.Message, StringComparison.Ordinal);
        Assert.Contains("'partner-feed'", conflict.Message, StringComparison.Ordinal);
        Assert.Empty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(AgreementEntryPoints))]
    public async Task Map_AgreementsForDifferentClients_AddsEndpoints(
        string entryPoint
    )
    {
        // Arrange
        await using var app = ScimEntryPoints.BuildHost(builder =>
        {
            builder.Services.AddSingleton(MemberAgreement("partner-feed"));
            builder.Services.AddSingleton(MemberAgreement("hr-feed"));
            builder.Services.AddSingleton(DuplicateAgreement("partner-feed", "POST"));
            builder.Services.AddSingleton(DuplicateAgreement("partner-feed", "PUT"));
        });

        var routes = app.MapGroup("/scim");

        // Act
        ScimEntryPoints
            .All[entryPoint](routes);

        // Assert
        Assert.NotEmpty(((IEndpointRouteBuilder)routes).DataSources);
    }

    [Theory]
    [MemberData(nameof(AgreementEntryPoints))]
    public async Task Map_MirroringAgreementWithoutACarrierStore_ThrowsNamingTheStore(
        string entryPoint
    )
    {
        // Arrange
        await using var app = ScimEntryPoints.BuildHost(builder => builder.Services.AddSingleton(MirroringAgreement()));

        var routes = app.MapGroup("/scim");

        // Act
        var error = Record.Exception(() => ScimEntryPoints
            .All[entryPoint](routes));

        // Assert
        Assert.Contains(
            nameof(IScimMemberCarrierStore),
            Assert.IsType<InvalidOperationException>(error)
                .Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AgreementEntryPoints))]
    public async Task Map_MirroringAgreementWithACarrierStore_AddsEndpoints(
        string entryPoint
    )
    {
        // Arrange
        await using var app = ScimEntryPoints.BuildHost(builder =>
        {
            builder.Services.AddSingleton(MirroringAgreement());
            builder.Services.AddScoped<IScimMemberCarrierStore>(_
                => throw new InvalidOperationException("Mapping must not construct the store."));
        });

        var routes = app.MapGroup("/scim");

        // Act
        ScimEntryPoints
            .All[entryPoint](routes);

        // Assert
        Assert.NotEmpty(((IEndpointRouteBuilder)routes).DataSources);
    }

    private static ScimMemberAgreement MemberAgreement(
        string client
    ) => new(
        "tenant",
        "source",
        client,
        ScimIdentityResourceTypes.User,
        "v1",
        new Dictionary<string, ScimMemberTarget> { ["Nick"] = ScimMemberTarget.AttributePath("displayName") });

    private static ScimMemberAgreement MirroringAgreement() => new(
        "tenant",
        "source",
        "partner-feed",
        ScimIdentityResourceTypes.User,
        "v1",
        new Dictionary<string, ScimMemberTarget> { ["Nick"] = ScimMemberTarget.AttributePath("displayName") })
    {
        MirrorInResponses = true,
    };

    private static ScimDuplicateAgreement DuplicateAgreement(
        string client,
        string method
    ) => new(
        "tenant",
        "source",
        client,
        method,
        "/Users",
        "v1",
        new Dictionary<string, ScimDuplicateChoice> { ["/userName"] = ScimDuplicateChoice.Last });
}
