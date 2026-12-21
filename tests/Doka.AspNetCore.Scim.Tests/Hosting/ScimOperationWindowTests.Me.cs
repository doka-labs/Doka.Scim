namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimOperationWindowTests
{
    [Theory]
    [InlineData("GET /Me")]
    [InlineData("PUT /Me")]
    [InlineData("PATCH /Me")]
    [InlineData("DELETE /Me")]
    public async Task SendMe_SubjectResolverNeverAnswers_Returns503OnceTheBudgetIsExhausted(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        var asked = fixture.StallSubjectResolution();

        // Act
        var sending = fixture.SendAsync(entry, cancellationToken);
        await asked.WaitAsync(cancellationToken);
        fixture.Clock.Jump(s_beyond);
        var (status, body) = await sending;

        // Assert
        AssertExhausted(status, body);
        Assert.Equal(before, await fixture.StateAsync(cancellationToken));
    }

    [Theory]
    [InlineData("GET /Me")]
    [InlineData("PUT /Me")]
    [InlineData("PATCH /Me")]
    [InlineData("DELETE /Me")]
    public async Task SendMe_SubjectResolutionOutlastsTheBudget_Returns503WithoutEffect(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        var before = await fixture.StateAsync(cancellationToken);
        fixture.JumpAtSubjectResolution(s_beyond);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        AssertExhausted(status, body);
        Assert.Equal(before, await fixture.StateAsync(cancellationToken));
    }

    [Theory]
    [InlineData("GET /Me")]
    [InlineData("PUT /Me")]
    [InlineData("PATCH /Me")]
    [InlineData("DELETE /Me")]
    public async Task SendMe_SubjectResolutionStaysWithinTheBudget_IsProcessed(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(cancellationToken);
        fixture.JumpAtSubjectResolution(s_within);

        // Act
        var (status, body) = await fixture.SendAsync(entry, cancellationToken);

        // Assert
        Assert.True(status is 200 or 204, $"{entry} returned {status}: {body}");
    }

    private sealed class SubjectProbe : IScimMeResolver
    {
        private readonly Hooks _hooks;

        internal SubjectProbe(
            Hooks hooks
        )
        {
            _hooks = hooks;
        }

        public async ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        )
        {
            if (_hooks.OnSubject is { } hook)
            {
                await hook(cancellationToken);
            }

            return new ScimMeBinding(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                ScimIdentityResourceTypes.User,
                _hooks.SubjectId);
        }
    }
}
