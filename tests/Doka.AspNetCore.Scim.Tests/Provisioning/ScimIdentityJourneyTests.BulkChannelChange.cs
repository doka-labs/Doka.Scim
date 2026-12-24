namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>A Bulk operation stays bound to the channel its request started on.</summary>
public sealed partial class ScimIdentityJourneyTests
{
    [Fact]
    public async Task PostBulkMe_CallerMovedToAnotherChannelAfterTheSave_Returns404WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        var access = App.Services.GetRequiredService<Access>();
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.Id = subjects.Target;
        var observedSave = false;
        _bulkSubjectChange = new ChangeAfterBulkSubjectSave(() =>
        {
            observedSave = true;
            access.Profile = ScimCompatibilityProfile.Okta;
        });

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            BulkMeActor,
            BulkMePacket("PATCH", null),
            cancellationToken);

        // Assert
        Assert.True(observedSave);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var envelope = await ReadAsync(response, cancellationToken);
        var operation = Assert.Single(
            envelope
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "404",
            operation
                .GetProperty("status")
                .GetString());

        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Target, cancellationToken));
    }
}
