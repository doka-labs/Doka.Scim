using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.AspNetCore.Scim.Tests.Rest;

namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>
///     The required extensions of a resource type, the operation budget, the admission and the refusal of a write
///     beside unsaved changes of the host stop the same write of every kind of input.
/// </summary>
public sealed partial class ScimPipelineRuleTests
{
    private const string Unavailable = "The configured access to this resource type is unavailable.";
    private const string Exhausted = "The configured SCIM operation time was exhausted.";
    private const string Unconfirmed = "The SCIM operation capacity could not be confirmed.";

    private const string InsideHostUnit =
        "A SCIM write cannot run inside a host transaction or beside unsaved host changes.";

    [Fact]
    public async Task Scim_PutWithoutReadOnARequiredExtension_Returns503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartWithoutTheBadgeAsync(cancellationToken);

        // Act
        var answer = await lab.ScimDetailAsync(HttpMethod.Put, "/Users/" + lab.Id, GivenUser, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.ServiceUnavailable, Unavailable), answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutWithoutReadOnARequiredExtension_Returns503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartWithoutTheBadgeAsync(cancellationToken);

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-1", GivenRecord, cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.ServiceUnavailable, Unavailable, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task File_RecordWithoutReadOnARequiredExtension_Throws503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await StartWithoutTheBadgeAsync(cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.FileAsync(GivenFileRecord, cancellationToken));

        // Assert
        AssertRefused(ScimHttpStatusCodes.ServiceUnavailable, Unavailable, error);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Scim_PutThatOutlastsTheBudget_Returns503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        ExhaustEachWrite(lab);

        // Act
        var answer = await lab.ScimDetailAsync(HttpMethod.Put, "/Users/" + lab.Id, GivenUser, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.ServiceUnavailable, Exhausted), answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutThatOutlastsTheBudget_Returns503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        ExhaustEachWrite(lab);

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-1", GivenRecord, cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.ServiceUnavailable, Exhausted, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task File_RecordThatOutlastsTheBudget_Throws503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        ExhaustEachWrite(lab);

        // Act
        var error = await Record.ExceptionAsync(() => lab.FileAsync(GivenFileRecord, cancellationToken));

        // Assert
        AssertRefused(ScimHttpStatusCodes.ServiceUnavailable, Exhausted, error);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Scim_PutWhileTheAdmissionCannotConfirmCapacity_Returns503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        lab.FailAdmission();

        // Act
        var answer = await lab.ScimDetailAsync(HttpMethod.Put, "/Users/" + lab.Id, GivenUser, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.ServiceUnavailable, Unconfirmed), answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutWhileTheAdmissionCannotConfirmCapacity_Returns503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        lab.FailAdmission();

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-1", GivenRecord, cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.ServiceUnavailable, Unconfirmed, answer);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task File_RecordWhileTheAdmissionCannotConfirmCapacity_Throws503AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        lab.FailAdmission();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FileAsync(GivenFileRecord, cancellationToken));

        // Assert
        AssertRefused(ScimHttpStatusCodes.ServiceUnavailable, Unconfirmed, error);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Scim_PutBesideUnsavedHostChanges_Returns500AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        lab.LeaveUnsavedHostChanges();

        // Act
        var answer = await lab.ScimDetailAsync(HttpMethod.Put, "/Users/" + lab.Id, GivenUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
        ScimTestExchange.AssertFailureDetail(InsideHostUnit, answer.Detail);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task Rest_PutBesideUnsavedHostChanges_Returns500AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        lab.LeaveUnsavedHostChanges();

        // Act
        var answer = await lab.RestAsync(HttpMethod.Put, "/users/P-1", GivenRecord, cancellationToken);

        // Assert
        AssertProblem(HttpStatusCode.InternalServerError, answer);
        ScimTestExchange.AssertFailureDetail(
            InsideHostUnit,
            answer
                .Body
                .GetProperty("detail")
                .GetString());

        await AssertUnchangedAsync(lab, cancellationToken);
    }

    [Fact]
    public async Task File_RecordBesideUnsavedHostChanges_Throws500AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await ScimPipelineLab.StartAsync(cancellationToken);
        lab.LeaveUnsavedHostChanges();

        // Act
        var error = await Record.ExceptionAsync(() => lab.FileAsync(GivenFileRecord, cancellationToken));

        // Assert
        AssertRefused(ScimHttpStatusCodes.InternalServerError, InsideHostUnit, error);
        await AssertUnchangedAsync(lab, cancellationToken);
    }

    private static async Task<ScimPipelineLab> StartWithoutTheBadgeAsync(
        CancellationToken cancellationToken
    )
    {
        var lab = await ScimPipelineLab.StartAsync(cancellationToken, userType: ScimPipelineLab.BadgedUserType);
        var badge = ScimPipelineLab.BadgedUserType.Extensions[1].Schema.Id;
        lab.Policy.CanReadSchema = schema => schema != badge;

        return lab;
    }

    /// <summary>Moves the clock beyond the write budget whenever a write is authorized.</summary>
    private static void ExhaustEachWrite(
        ScimPipelineLab lab
    ) => lab.Policy.BeforeResolve = (operation, _) =>
    {
        if (operation is ScimProvisioningOperation.Replace or ScimProvisioningOperation.Patch)
        {
            lab.Clock.Jump(TimeSpan.FromSeconds(31));
        }

        return Task.CompletedTask;
    };

    private static void AssertProblem(
        HttpStatusCode expected,
        string detail,
        ScimRestAnswer answer
    )
    {
        AssertProblem(expected, answer);
        Assert.Equal(
            detail,
            answer
                .Body
                .GetProperty("detail")
                .GetString());
    }

    private static void AssertRefused(
        int status,
        string detail,
        Exception? error
    )
    {
        var refused = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((status, detail), (refused.Status, refused.Message));
    }
}
