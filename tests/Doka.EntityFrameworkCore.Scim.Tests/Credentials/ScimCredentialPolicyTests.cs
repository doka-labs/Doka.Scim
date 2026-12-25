using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

/// <summary>How the processor treats the assignment policy of the host and the shipped one.</summary>
public sealed class ScimCredentialPolicyTests
{
    private const string Accepted = "violet anchors drift past noon";
    private static readonly ScimResourceTypeDefinition s_user = ScimIdentityResourceTypes.User;
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PrepareAsync_HostPolicy_ReceivesThePreparedPasswordAndTheScope()
    {
        // Arrange
        using var rig = new Rig(new ScimRecordingPolicy());

        // Act
        await rig.PrepareAsync("cafe\u0301 at the harbor");

        // Assert
        var decision = Assert.Single(rig.Host.Decisions);
        Assert.Equal(
            ("tenant", "source", "caf\u00e9 at the harbor"),
            (decision.TenantId, decision.SourceId, decision.Password));
    }

    [Fact]
    public async Task PrepareAsync_RefusingHostPolicy_Returns400WithoutDerivation()
    {
        // Arrange
        using var rig = new Rig(new ScimRecordingPolicy { Decide = _ => false });

        // Act
        var error = await Record.ExceptionAsync(() => rig.PrepareAsync(Accepted));

        // Assert
        AssertStatus(400, error);
        Assert.Empty(rig.Cryptography.Inputs);
    }

    [Fact]
    public async Task PrepareAsync_ThrowingHostPolicy_Returns503WithoutItsMessageOrDerivation()
    {
        // Arrange
        using var rig = new Rig(
            new ScimRecordingPolicy { Decide = password => throw new InvalidOperationException(password) });

        // Act
        var error = await Record.ExceptionAsync(() => rig.PrepareAsync(Accepted));

        // Assert
        AssertStatus(503, error);
        Assert.DoesNotContain(Accepted, error?.ToString(), StringComparison.Ordinal);
        Assert.Empty(rig.Cryptography.Inputs);
    }

    [Fact]
    public async Task PrepareAsync_PolicyThatFailedToInitialize_Returns500WithoutDerivation()
    {
        // Arrange
        using var rig = new Rig(
            new ScimRecordingPolicy { Ready = _ => Task.FromException(new InvalidOperationException("list lost")) });

        // Act
        var error = await Record.ExceptionAsync(() => rig.PrepareAsync(Accepted));

        // Assert
        AssertStatus(500, error);
        Assert.DoesNotContain("list lost", error?.ToString(), StringComparison.Ordinal);
        Assert.Empty(rig.Host.Decisions);
        Assert.Empty(rig.Cryptography.Inputs);
    }

    [Fact]
    public async Task PrepareAsync_PolicyBecomesReadyWithinTheBudget_DerivesAVerifier()
    {
        // Arrange
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var rig = new Rig(new ScimRecordingPolicy { Ready = token => ready.Task.WaitAsync(token) });

        // Act
        var pending = rig.PrepareAsync(Accepted);
        var decisionsBefore = rig.Host.Decisions.Count;
        ready.SetResult();
        var prepared = await pending;

        // Assert
        Assert.Equal(0, decisionsBefore);
        Assert.NotNull(prepared?.Verifier);
    }

    [Fact]
    public async Task PrepareAsync_BudgetEndsBeforeThePolicyIsReady_IsCanceledWithoutDerivation()
    {
        // Arrange
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
        using var rig = new Rig(
            new ScimRecordingPolicy { Ready = token => Task.Delay(Timeout.InfiniteTimeSpan, token) });

        // Act
        var pending = rig.PrepareAsync(Accepted, cancellationToken: budget.Token);
        await budget.CancelAsync();
        var error = await Record.ExceptionAsync(() => pending);

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Empty(rig.Host.Decisions);
        Assert.Empty(rig.Cryptography.Inputs);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("house rule harbor")]
    public async Task PrepareAsync_HostPolicyExtendingTheShippedList_RefusesByBothRules(
        string password
    )
    {
        // Arrange
        using var rig = new Rig(new ExtendedPolicy());

        // Act
        var error = await Record.ExceptionAsync(() => rig.PrepareAsync(password));

        // Assert
        AssertStatus(400, error);
        Assert.Empty(rig.Cryptography.Inputs);
    }

    [Fact]
    public async Task PrepareAsync_HostPolicyExtendingTheShippedList_AcceptsAnUnlistedPassword()
    {
        // Arrange
        using var rig = new Rig(new ExtendedPolicy());

        // Act
        var prepared = await rig.PrepareAsync(Accepted);

        // Assert
        Assert.NotNull(prepared?.Verifier);
    }

    [Theory]
    [InlineData(14)]
    [InlineData(1025)]
    public async Task PrepareAsync_ShippedPolicyOutsideItsLengths_Returns400WithoutDerivation(
        int length
    )
    {
        // Arrange
        using var rig = new Rig(new ScimOfflinePasswordPolicy());

        // Act
        var error = await Record.ExceptionAsync(() => rig.PrepareAsync(Unlisted(length)));

        // Assert
        AssertStatus(400, error);
        Assert.Empty(rig.Cryptography.Inputs);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(1024)]
    public async Task PrepareAsync_ShippedPolicyAtItsLengths_DerivesAVerifier(
        int length
    )
    {
        // Arrange
        using var rig = new Rig(new ScimOfflinePasswordPolicy());

        // Act
        var prepared = await rig.PrepareAsync(Unlisted(length));

        // Assert
        Assert.NotNull(prepared?.Verifier);
    }

    [Fact]
    public async Task PrepareAsync_OneCodePointOverAConfiguredMaximum_Returns400()
    {
        // Arrange
        using var rig = new Rig(
            new ScimOfflinePasswordPolicy(),
            profile: new ScimPasswordProfile(maximumCodePoints: 64));

        // Act
        var error = await Record.ExceptionAsync(() => rig.PrepareAsync(Unlisted(65)));

        // Assert
        AssertStatus(400, error);
    }

    [Fact]
    public void Constructor_MaximumBelowTheMinimum_ThrowsArgumentOutOfRangeException()
    {
        // Act
        var error = Record.Exception(() => new ScimPasswordProfile(minimumCodePoints: 20, maximumCodePoints: 19));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public async Task PrepareAsync_PasswordEqualToTheUserNameWithoutAGrant_Returns400()
    {
        // Arrange
        using var rig = new Rig(new ScimOfflinePasswordPolicy());

        // Act
        var error = await Record.ExceptionAsync(() => rig.PrepareAsync(
            "Harbor.Master@anchor.example",
            Resource("harbor.master@anchor.example")));

        // Assert
        AssertStatus(400, error);
        Assert.Empty(rig.Cryptography.Inputs);
    }

    [Fact]
    public async Task PrepareAsync_GrantThatRefusesEveryPath_StillComparesTheUserName()
    {
        // Arrange
        using var rig = new Rig(new ScimRecordingPolicy(), new Grant((_, _) => false));

        // Act
        await rig.PrepareAsync(Accepted, Resource("harbor.master"));

        // Assert
        Assert.Equal(
            ["harbor.master"],
            Assert.Single(rig.Host.Decisions)
                .Context);
    }

    [Theory]
    [InlineData("Harbor Master of Kiel")]
    [InlineData("Marguerite-Alexandra")]
    [InlineData("harbor.master.office")]
    public async Task PrepareAsync_DisplayNameNamePartOrEmailLocalPart_IsNoContextValue(
        string password
    )
    {
        // Arrange
        using var rig = new Rig(new ScimOfflinePasswordPolicy(), new Grant((_, _) => true));

        // Act
        var prepared = await rig.PrepareAsync(password, Resource("login"));

        // Assert
        Assert.NotNull(prepared?.Verifier);
    }

    [Fact]
    public async Task PrepareAsync_ThrowingContextGrant_Returns500WithoutItsMessageOrDerivation()
    {
        // Arrange
        using var rig = new Rig(
            new ScimRecordingPolicy(),
            new Grant((_, value) => throw new InvalidOperationException(value)));

        // Act
        var error = await Record.ExceptionAsync(() => rig.PrepareAsync(Accepted, Resource("login")));

        // Assert
        AssertStatus(500, error);
        Assert.DoesNotContain("harbor.master.office", error?.ToString(), StringComparison.Ordinal);
        Assert.Empty(rig.Cryptography.Inputs);
    }

    [Fact]
    public async Task VerifyAsync_PolicyThatWouldNowRefuseThePassword_StillAcceptsTheStoredVerifier()
    {
        // Arrange
        using var before = new Rig(new ScimRecordingPolicy());
        var verifier = Assert.IsType<ScimPasswordVerifier>((await before.PrepareAsync("abcd1234"))?.Verifier);
        using var after = new Rig(new ScimRecordingPolicy { Decide = _ => false });

        // Act
        var verified = await after.Processor.VerifyAsync(
            s_scope,
            verifier,
            "abcd1234".AsMemory(),
            TestCancellationToken);

        // Assert
        Assert.True(verified);
        Assert.Empty(after.Host.Decisions);
    }

    [Fact]
    public async Task ScimOfflinePasswordPolicy_Created_DoesNotLoadTheList()
    {
        // Arrange
        var list = new ScimPasswordBlocklist(ScimPasswordBlocklistIndex.LoadEmbedded);

        // Act
        using var rig = new Rig(new ScimOfflinePasswordPolicy(list));

        // Assert
        Assert.NotNull(rig.Processor);

        // WHY: The list loads on the thread pool, so a count could still be zero after an early start; waiting for a
        // list that nobody activated fails at once.
        await Assert.ThrowsAsync<InvalidOperationException>(() => list.WaitUntilReadyAsync(TestCancellationToken));
    }

    [Fact]
    public async Task PrepareAsync_ShippedPolicyWithoutActivation_LoadsTheListOnce()
    {
        // Arrange
        var loads = 0;
        var list = new ScimPasswordBlocklist(() =>
        {
            Interlocked.Increment(ref loads);

            return ScimPasswordBlocklistIndex.LoadEmbedded();
        });

        using var rig = new Rig(new ScimOfflinePasswordPolicy(list));

        // Act
        await rig.PrepareAsync(Accepted);
        await rig.PrepareAsync(Accepted);

        // Assert
        Assert.Equal(1, loads);
        Assert.Equal(2, rig.Cryptography.Inputs.Count);
    }

    [Fact]
    public async Task AddScimPasswordProcessing_HostCryptographyAndPolicy_ReplaceTheShippedOnes()
    {
        // Arrange
        var policy = new ScimRecordingPolicy();
        await using var services = new ServiceCollection()
            .AddSingleton<IScimPasswordAssignmentPolicy>(policy)
            .AddSingleton<IScimPasswordCryptography, ScimArgon2id>()
            .AddScimPasswordProcessing<ScimRecordingCryptography>()
            .BuildServiceProvider();

        await using var scope = services.CreateAsyncScope();

        // Act
        await scope
            .ServiceProvider
            .GetRequiredService<ScimCredentialProcessor>()
            .PrepareAsync(s_scope, s_user, Inputs(Accepted), TestCancellationToken);

        // Assert
        var cryptography = Assert.IsType<ScimRecordingCryptography>(
            Assert.Single(services.GetServices<IScimPasswordCryptography>()));

        Assert.Single(cryptography.Inputs);
        Assert.Single(policy.Decisions);
        Assert.Same(policy, Assert.Single(services.GetServices<IScimPasswordAssignmentPolicy>()));
    }

    private static void AssertStatus(
        int expected,
        Exception? error
    ) => Assert.Equal(
        expected,
        Assert.IsType<ScimProtocolException>(error)
            .Status);

    private static string Unlisted(
        int length
    ) => string.Concat(
        Enumerable
            .Range(0, length)
            .Select(index => (char)('a' + index * index % 23)));

    private static JsonElement Resource(
        string userName
    ) => JsonSerializer.SerializeToElement(
        new
        {
            userName,
            displayName = "Harbor Master of Kiel",
            name = new { givenName = "Marguerite-Alexandra" },
            emails = new[] { new { value = "harbor.master.office@anchor.example" } },
        });

    private static ImmutableArray<ScimWriteOnlyInput> Inputs(
        string password
    ) => ScimResourceInputValidator
        .Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new Dictionary<string, object>
                {
                    ["schemas"] = new[] { s_user.BaseSchema.Id },
                    ["userName"] = "login",
                    ["password"] = password,
                }),
            s_user)
        .GetWriteOnlyValues();

    private sealed class Rig : IDisposable
    {
        private readonly ScimKdfCapacity _capacity = new();
        private readonly IScimPasswordAssignmentPolicy _policy;

        public Rig(
            IScimPasswordAssignmentPolicy policy,
            IScimPasswordContextGrant? grant = null,
            ScimPasswordProfile? profile = null
        )
        {
            _policy = policy;
            Processor = new ScimCredentialProcessor(
                new ScimPasswordPreparation(),
                policy,
                Cryptography,
                _capacity,
                profile: profile,
                contextGrant: grant);
        }

        internal ScimRecordingCryptography Cryptography { get; } = new();

        internal ScimCredentialProcessor Processor { get; }

        internal ScimRecordingPolicy Host => Assert.IsType<ScimRecordingPolicy>(_policy);

        public void Dispose() => _capacity.Dispose();

        internal Task<ScimPreparedCredentialChange?> PrepareAsync(
            string password,
            JsonElement resource = default,
            CancellationToken? cancellationToken = null
        ) => Processor.PrepareAsync(
            s_scope,
            s_user,
            Inputs(password),
            resource,
            cancellationToken ?? TestCancellationToken);
    }

    /// <summary>A host rule on top of the shipped list, without the shipped length limits.</summary>
    private sealed class ExtendedPolicy : IScimPasswordAssignmentPolicy
    {
        private readonly ScimOfflinePasswordPolicy _shipped = new();

        public Task WaitUntilReadyAsync(
            CancellationToken cancellationToken
        ) => _shipped.WaitUntilReadyAsync(cancellationToken);

        public bool Allows(
            ScimProvisioningScope scope,
            ReadOnlySpan<byte> prepared,
            IReadOnlyList<string> context
        ) => _shipped.Allows(scope, prepared, context) && !prepared.StartsWith("house rule"u8);
    }

    private sealed class Grant : IScimPasswordContextGrant
    {
        private readonly Func<string, string, bool> _allows;

        public Grant(
            Func<string, string, bool> allows
        )
        {
            _allows = allows;
        }

        public bool Allows(
            ScimProvisioningScope scope,
            string path,
            string value
        ) => _allows(path, value);

        public IReadOnlyList<string> GetServiceNames(
            ScimProvisioningScope scope
        ) => [];
    }
}
