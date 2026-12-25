using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimListDisplayChangeTests
{
    private static readonly string s_certificate = Certificate();

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task Write_DisplayOfAListElement_StoresTheNewTextUnderANewVersion(
        string method,
        string list
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken, "," + Members(list, "First"));
        var path = "/Users/" + created.Id();
        var body = method == "PUT"
            ? $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"subject",{{Members(list, "Second")}}}"""
            : $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
            + $$"""{"op":"replace","path":"{{list}}[type eq \"work\"].display","value":"Second"}]}""";

        // Act
        await host.ReadAsync(new HttpMethod(method), path, HttpStatusCode.OK, cancellationToken, body);

        // Assert
        var after = await host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.OK, cancellationToken);
        var element = Assert.Single(
            after
                .GetProperty(list)
                .EnumerateArray());

        Assert.Equal(
            "Second",
            element
                .GetProperty("display")
                .GetString());

        Assert.NotEqual(created.Version(), after.Version());
    }

    public static MatrixTheoryData<string, string> Changes() => new(
        ["PUT", "PATCH"],
        ["emails", "phoneNumbers", "ims", "photos", "entitlements", "roles", "x509Certificates"]);

    private static string Members(
        string list,
        string display
    )
    {
        var value = list switch
        {
            "emails" => "a@example.com",
            "phoneNumbers" => "tel:+1-201-555-0123",
            "photos" => "https://example.com/photo.png",
            "x509Certificates" => s_certificate,
            _ => "value",
        };

        return $$"""
            "{{list}}":[{"value":"{{value}}","type":"work","display":"{{display}}"}]
            """;
    }

    private static string Certificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Fixture", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddDays(1));

        return Convert.ToBase64String(certificate.RawData);
    }
}
