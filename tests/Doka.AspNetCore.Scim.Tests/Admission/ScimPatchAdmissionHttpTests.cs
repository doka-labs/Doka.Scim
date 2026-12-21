using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed class ScimPatchAdmissionHttpTests
{
    private const string Occupied = "The configured SCIM operation capacity is occupied.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";

    private const string ManyOperations = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
        {"op":"replace","path":"displayName","value":"one"},
        {"op":"replace","path":"nickName","value":"two"},
        {"op":"add","path":"title","value":"three"},
        {"op":"replace","path":"name.givenName","value":"four"},
        {"op":"replace","path":"name.familyName","value":"five"},
        {"op":"add","path":"emails","value":[{"value":"b@example.com","type":"home"}]},
        {"op":"replace","path":"emails[type eq \"work\"].value","value":"c@example.com"},
        {"op":"remove","path":"emails[type eq \"home\"]"},
        {"op":"replace","path":"active","value":false},
        {"op":"replace","path":"locale","value":"en-US"},
        {"op":"remove","path":"nickName"},
        {"op":"replace","path":"displayName","value":"final"}
        ]}
        """;

    [Fact]
    public async Task Patch_ManyOperationsWithOnePermit_AppliesAllWithinASingleEntry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        await using var host = await StartAsync(probe, new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        probe.Reset();

        // Act
        var (patchedStatus, patched) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            ManyOperations);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchedStatus);
        Assert.Equal(1, probe.Entries);
        Assert.Equal(0, probe.Attempts);
        Assert.Equal(1, probe.Peak);
        Assert.Equal(0, probe.Held);
        Assert.Equal(
            "final",
            patched
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            "three",
            patched
                .GetProperty("title")
                .GetString());

        Assert.False(
            patched
                .GetProperty("active")
                .GetBoolean());

        Assert.False(patched.TryGetProperty("nickName", out _));
        Assert.Equal(
            "c@example.com",
            Assert
                .Single(
                    patched
                        .GetProperty("emails")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task Patch_ManyOperationsInProgressWithTwoPermits_OccupiesExactlyOne()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 2 });
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartAsync(probe, policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var (working, proceed) = PauseTheAdmittedPatch(policy);
        probe.Reset();

        // Act
        var patching = host.AnswerAsync(HttpMethod.Patch, "/Users/" + id, cancellationToken, ManyOperations);

        await ScimAdmissionProbe.ReachedAsync(working.WaitAsync(cancellationToken), patching);
        var heldByThePatch = probe.Held;
        var spare = await probe.Budget.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var beyond = await probe.Budget.TryEnterAsync(ScimAdmissionUse.Request, cancellationToken);
        spare?.Dispose();
        proceed.SetResult();
        var (patchedStatus, patched) = await patching;

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchedStatus);
        Assert.Equal(1, heldByThePatch);
        Assert.NotNull(spare);
        Assert.Null(beyond);
        Assert.Equal(1, probe.Entries);
        Assert.Equal(0, probe.Attempts);
        Assert.Equal(1, probe.Peak);
        Assert.Equal(
            "final",
            patched
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task Create_WhileAPatchWithManyOperationsHoldsTheOnlyPermit_Returns503WithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 1 });
        var policy = new ScimProviderTestPolicy();
        await using var host = await StartAsync(probe, policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var (working, proceed) = PauseTheAdmittedPatch(policy);
        var patching = host.AnswerAsync(HttpMethod.Patch, "/Users/" + id, cancellationToken, ManyOperations);

        await ScimAdmissionProbe.ReachedAsync(working.WaitAsync(cancellationToken), patching);

        // Act
        using var rejected = await host.SendAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"created"}""");

        var text = await rejected.Content.ReadAsStringAsync(cancellationToken);
        var journalWhileRejected = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        proceed.SetResult();
        var (patchedStatus, patched) = await patching;
        var (createdStatus, created) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22created%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchedStatus);
        Assert.Equal(HttpStatusCode.OK, createdStatus);
        using var error = JsonDocument.Parse(text);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            Occupied,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(journal, journalWhileRejected);
        Assert.Equal(
            0,
            created
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            "final",
            patched
                .GetProperty("displayName")
                .GetString());
    }

    private static Task<ScimProviderTestHost> StartAsync(
        ScimAdmissionProbe probe,
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    )
    {
        var registered = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton<IScimAdmissionCoordinator>(probe),
            BeforeResolve = (operation, callbackCancellationToken)
                => policy.BeforeResolve?.Invoke(operation, callbackCancellationToken) ?? Task.CompletedTask,
        };

        return ScimProviderTestHost.StartAsync(registered, cancellationToken);
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => Assert.IsType<string>(
        (await host.CreateUserAsync(
            "existing",
            cancellationToken,
            ""","emails":[{"value":"a@example.com","type":"work"}]"""))
        .GetProperty("id")
        .GetString(),
        exactMatch: false);

    /// <summary>Holds a PATCH at the authorization it repeats under its permit, after the first one.</summary>
    private static (Task Working, TaskCompletionSource Proceed) PauseTheAdmittedPatch(
        ScimProviderTestPolicy policy
    )
    {
        var working = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var authorizations = 0;
        policy.BeforeResolve = async (operation, cancellationToken) =>
        {
            if (operation == ScimProvisioningOperation.Patch
                && Interlocked.Increment(ref authorizations) == 2)
            {
                working.SetResult();
                await proceed.Task.WaitAsync(cancellationToken);
            }
        };

        return (working.Task, proceed);
    }
}
