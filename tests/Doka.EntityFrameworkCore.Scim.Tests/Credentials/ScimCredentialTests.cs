using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

public sealed class ScimCredentialTests
{
    private const string HistoricPassword = "testing historic field";
    private static readonly ScimResourceTypeDefinition s_user = ScimIdentityResourceTypes.User;
    private static readonly ScimProvisioningScope s_scope = new("tenant", "Okta source", "actor");
    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task VerifyAsync_HistoricVerifierAfterPepperRotation_AcceptsTheExactPassword()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var historic = await ArrangeHistoricVerifierAsync(capacity, TestCancellationToken);

        // Act
        var verified = await historic.Reader.VerifyAsync(
            s_scope,
            historic.Verifier,
            HistoricPassword.AsMemory(),
            TestCancellationToken);

        // Assert
        Assert.True(verified);
        Assert.Equal(1, historic.Pepper.HistoricReads);
    }

    [Fact]
    public async Task VerifyAsync_HistoricVerifierWithDifferentCase_RejectsThePassword()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var historic = await ArrangeHistoricVerifierAsync(capacity, TestCancellationToken);

        // Act
        var verified = await historic.Reader.VerifyAsync(
            s_scope,
            historic.Verifier,
            "Testing historic field".AsMemory(),
            TestCancellationToken);

        // Assert
        Assert.False(verified);
    }

    [Fact]
    public async Task VerifyAsync_HistoricVerifierInAnotherSource_IsUnavailableAfterTheExactPepperLookup()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var historic = await ArrangeHistoricVerifierAsync(capacity, TestCancellationToken);

        // Act
        var unavailableFailure = await Record.ExceptionAsync(() => historic.Reader.VerifyAsync(
            new ScimProvisioningScope(s_scope.TenantId, "another-source", s_scope.ActorId),
            historic.Verifier,
            HistoricPassword.AsMemory(),
            TestCancellationToken));

        // Assert
        var unavailable = Assert.IsType<ScimProtocolException>(unavailableFailure);
        Assert.Equal(503, unavailable.Status);
        Assert.Equal(1, historic.Pepper.HistoricReads);
    }

    [Theory]
    [InlineData(nameof(ScimPasswordVerifier.RecordVersion))]
    [InlineData(nameof(ScimPasswordVerifier.Preparation))]
    [InlineData(nameof(ScimPasswordVerifier.Algorithm))]
    [InlineData(nameof(ScimPasswordVerifier.AlgorithmVersion))]
    [InlineData(nameof(ScimPasswordVerifier.MemoryKiB))]
    [InlineData(nameof(ScimPasswordVerifier.PepperContext))]
    [InlineData(nameof(ScimPasswordVerifier.PepperReference))]
    public async Task VerifyAsync_HistoricVerifierWithAnUnusableMember_IsUnavailableWithoutAPepperLookup(
        string member
    )
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var historic = await ArrangeHistoricVerifierAsync(capacity, TestCancellationToken);
        Spoil(historic.Verifier, member);

        // Act
        var corruptFailure = await Record.ExceptionAsync(() => historic.Reader.VerifyAsync(
            s_scope,
            historic.Verifier,
            HistoricPassword.AsMemory(),
            TestCancellationToken));

        // Assert
        var corrupt = Assert.IsType<ScimProtocolException>(corruptFailure);
        Assert.Equal(503, corrupt.Status);
        Assert.Equal(0, historic.Pepper.HistoricReads);
    }

    // WHY: Withdrawing the permission while the assignment waits for capacity and restoring it afterwards is one
    // concurrency scenario; the contract is that the permission is checked again right before derivation.
    [Fact]
    public async Task PrepareAsync_PermissionWithdrawnWhileQueued_RechecksTheFieldPermissionBeforeDerivation()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity(queueLimit: 1, wait: TimeSpan.FromSeconds(10));
        var crypto = new RecordingAdapter();
        var processor = new ScimCredentialProcessor(new ScimPasswordPreparation(), new HostPolicy(), crypto, capacity);
        var permitted = true;

        // WHY: The case changes permitted between the calls on purpose, and the callback has to see the value of that
        // moment.
        // ReSharper disable once AccessToModifiedClosure
        var scope = s_scope.WithWritePolicy((_, field) => field != "password" || Volatile.Read(ref permitted));
        var inputs = Body("synthetic example")
            .GetWriteOnlyValues();

        // Act
        await capacity.EnterAsync(TestCancellationToken);
        var pending = processor.PrepareAsync(scope, s_user, inputs, TestCancellationToken);

        var queued = !pending.IsCompleted;
        Volatile.Write(ref permitted, false);
        capacity.Exit();
        var denied = await Record.ExceptionAsync(() => pending);
        var callsAfterDenial = crypto.Calls;
        Volatile.Write(ref permitted, true);
        var restored = await processor.PrepareAsync(scope, s_user, inputs, TestCancellationToken);

        // Assert
        Assert.True(queued);
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(denied)
                .Status);

        Assert.Equal(0, callsAfterDenial);
        Assert.NotNull(restored?.Verifier);
        Assert.Equal(1, crypto.Calls);
    }

    [Fact]
    public async Task PrepareAsync_BaselineOfflinePolicyWithShortPassword_RejectsWithoutDerivation()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var crypto = new RecordingAdapter();
        var baseline = new ScimCredentialProcessor(
            new ScimPasswordPreparation(),
            new ScimOfflinePasswordPolicy(),
            crypto,
            capacity);

        // Act
        var deniedFailure = await Record.ExceptionAsync(() => baseline.PrepareAsync(
            s_scope,
            s_user,
            ShortPasswordInputs(),
            TestCancellationToken));

        // Assert
        var denied = Assert.IsType<ScimProtocolException>(deniedFailure);
        Assert.Equal(400, denied.Status);
        Assert.Equal(0, crypto.Calls);
    }

    [Fact]
    public async Task PrepareAsync_ReplacedAssignmentPolicyWithShortPassword_DerivesAVerifier()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var crypto = new RecordingAdapter();
        var replacement = new ScimCredentialProcessor(
            new ScimPasswordPreparation(),
            new HostPolicy(),
            crypto,
            capacity);

        // Act
        var prepared = await replacement.PrepareAsync(s_scope, s_user, ShortPasswordInputs(), TestCancellationToken);

        // Assert
        Assert.NotNull(prepared?.Verifier);
        Assert.Equal(1, crypto.Calls);
    }

    // WHY: Cancelling a running derivation, probing the shared capacity and letting the derivation finish is one
    // concurrency scenario; the contract is that the capacity stays occupied until the actual derivation ends.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrepareAsync_CancelledRunningDerivation_KeepsSharedCapacityUntilTheDerivationFinishes(
        bool comparison
    )
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        using var started = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        var crypto = new RecordingAdapter(() =>
        {
            // WHY: The callback runs during an operation this method awaits, before started is disposed.
            // ReSharper disable once AccessToDisposedClosure
            started.Set();

            // WHY: The callback runs during an operation this method awaits, before finish is disposed.
            // ReSharper disable once AccessToDisposedClosure
            finish.Wait(TestCancellationToken);
        });

        var service = new ScimCredentialProcessor(new ScimPasswordPreparation(), new HostPolicy(), crypto, capacity);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);
        var inputs = Body("admission example 12345")
            .GetWriteOnlyValues();

        var verifier = await PrepareInitialVerifierAsync(capacity, inputs, TestCancellationToken);

        // Act
        Task first = comparison
            ? service.VerifyAsync(s_scope, verifier, "admission example 12345".AsMemory(), cancel.Token)
            : service.PrepareAsync(s_scope, s_user, inputs, cancel.Token);

        Exception? busy;
        int callsWhileBusy;
        try
        {
            started.Wait(TestCancellationToken);
            await cancel.CancelAsync();
            busy = await Record.ExceptionAsync(() => service.PrepareAsync(
                new ScimProvisioningScope("other", "other", "actor"),
                s_user,
                inputs,
                TestCancellationToken));

            callsWhileBusy = crypto.Calls;
        }
        finally
        {
            finish.Set();
        }

        var firstOutcome = await Record.ExceptionAsync(() => first);
        var next = await service.PrepareAsync(s_scope, s_user, inputs, TestCancellationToken);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(busy);
        Assert.Equal(503, rejected.Status);
        Assert.Null(rejected.ScimType);
        Assert.Equal(1, callsWhileBusy);
        Assert.IsType<OperationCanceledException>(firstOutcome, exactMatch: false);
        Assert.NotNull(next?.Verifier);
    }

    [Fact]
    public async Task PrepareAsync_HostDerivationError_IsRedactedAndProducesNoVerifier()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var crypto = new RecordingAdapter(() => throw new InvalidOperationException("private-test-value"));
        var service = new ScimCredentialProcessor(new ScimPasswordPreparation(), new HostPolicy(), crypto, capacity);

        // Act
        var errorFailure = await Record.ExceptionAsync(() => service.PrepareAsync(
            s_scope,
            s_user,
            Body("private-test-value")
                .GetWriteOnlyValues(),
            TestCancellationToken));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(errorFailure);
        Assert.Equal(503, error.Status);
        Assert.DoesNotContain("private-test-value", error.ToString(), StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData("EXPECTED ACCOUNT CANDIDATE")]
    [InlineData("allowed@example.org")]
    [InlineData("Host Service Password")]
    public async Task PrepareAsync_OfflinePolicyWithAuthorizedContextValue_RejectsThePasswordWithoutDerivation(
        string blocked
    )
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var crypto = new RecordingAdapter();
        var service = await ActivateOfflineServiceAsync(crypto, capacity, TestCancellationToken);

        // Act
        var rejectedFailure = await Record.ExceptionAsync(() => service.PrepareAsync(
            s_scope,
            s_user,
            Body(blocked)
                .GetWriteOnlyValues(),
            OfflineContext(),
            TestCancellationToken));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(rejectedFailure);
        Assert.Equal(400, rejected.Status);
        Assert.Equal(0, crypto.Calls);
    }

    [Fact]
    public async Task PrepareAsync_OfflinePolicyWithUnauthorizedContextValue_IgnoresTheValueAndDerivesAVerifier()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var crypto = new RecordingAdapter();
        var service = await ActivateOfflineServiceAsync(crypto, capacity, TestCancellationToken);

        // Act
        var prepared = await service.PrepareAsync(
            s_scope,
            s_user,
            Body("hidden@private.example")
                .GetWriteOnlyValues(),
            OfflineContext(),
            TestCancellationToken);

        // Assert
        Assert.NotNull(prepared?.Verifier);
    }

    [Fact]
    public void Compute_ContextAndCredentialWithEmbeddedZero_MacsTheLengthDelimitedMessage()
    {
        // Arrange
        var key = new TestPepperKey("context");
        var actual = new byte[32];

        // Act
        ScimPepperMessage.Compute(key, "context", "ab\0cd"u8, actual);

        // Assert
        Assert.Equal(ExpectedPepperMac(), actual);
    }

    [Fact]
    public void Compute_ContextBoundaryShiftedIntoTheCredential_ProducesADifferentMac()
    {
        // Arrange
        var actual = new byte[32];

        // Act
        ScimPepperMessage.Compute(new TestPepperKey("contexta"), "contexta", "b\0cd"u8, actual);

        // Assert
        Assert.NotEqual(ExpectedPepperMac(), actual);
    }

    [Fact]
    public void SourceContext_TenantAndSourceBoundaryShifted_ProducesDifferentContexts()
    {
        // Act
        var left = ScimPasswordPepperKey.SourceContext(new ScimProvisioningScope("ab", "c", "one"));
        var right = ScimPasswordPepperKey.SourceContext(new ScimProvisioningScope("a", "bc", "two"));

        // Assert
        Assert.NotEqual(left, right);
    }

    [Fact]
    public void SourceContext_SameTenantAndSourceWithAnotherActor_ProducesTheSameContext()
    {
        // Act
        var left = ScimPasswordPepperKey.SourceContext(new ScimProvisioningScope("a", "bc", "one"));
        var right = ScimPasswordPepperKey.SourceContext(new ScimProvisioningScope("a", "bc", "two"));

        // Assert
        Assert.Equal(left, right);
    }

    private static void Spoil(
        ScimPasswordVerifier verifier,
        string member
    )
    {
        switch (member)
        {
            case nameof(ScimPasswordVerifier.RecordVersion):
                verifier.RecordVersion = 2;
                break;
            case nameof(ScimPasswordVerifier.Preparation):
                verifier.Preparation = "OpaqueString-Unicode17-UTF8";
                break;
            case nameof(ScimPasswordVerifier.Algorithm):
                verifier.Algorithm = "argon2i";
                break;
            case nameof(ScimPasswordVerifier.AlgorithmVersion):
                verifier.AlgorithmVersion = 16;
                break;
            case nameof(ScimPasswordVerifier.MemoryKiB):
                verifier.MemoryKiB = int.MaxValue;
                break;
            case nameof(ScimPasswordVerifier.PepperContext):
                verifier.PepperContext = null;
                break;
            case nameof(ScimPasswordVerifier.PepperReference):
                verifier.PepperReference = null;
                break;
            default:
                throw new InvalidOperationException("The member has no unusable value.");
        }
    }

    private static async Task<HistoricVerifier> ArrangeHistoricVerifierAsync(
        ScimKdfCapacity capacity,
        CancellationToken cancellationToken
    )
    {
        var pepper = new RotatingPepper();
        var previous = new ScimPasswordProfile(128, 1);
        var writer = new ScimCredentialProcessor(
            new ScimPasswordPreparation(),
            new HostPolicy(),
            new ScimArgon2id(),
            capacity,
            pepper,
            previous);

        var verifier = Assert.IsType<ScimPasswordVerifier>(
            Assert.IsType<ScimPreparedCredentialChange>(
                    await writer.PrepareAsync(
                        s_scope,
                        s_user,
                        Body(HistoricPassword)
                            .GetWriteOnlyValues(),
                        cancellationToken),
                    exactMatch: false)
                .Verifier,
            exactMatch: false);

        pepper.Rotate();
        var current = new ScimPasswordProfile { HistoricalProfiles = [previous] };
        var reader = new ScimCredentialProcessor(
            new ScimPasswordPreparation(),
            new HostPolicy(),
            new ScimArgon2id(),
            capacity,
            pepper,
            current);

        return new HistoricVerifier(reader, verifier, pepper);
    }

    private static async Task<ScimPasswordVerifier> PrepareInitialVerifierAsync(
        ScimKdfCapacity capacity,
        ImmutableArray<ScimWriteOnlyInput> inputs,
        CancellationToken cancellationToken
    )
    {
        var initial = new ScimCredentialProcessor(
            new ScimPasswordPreparation(),
            new HostPolicy(),
            new RecordingAdapter(),
            capacity);

        return Assert.IsType<ScimPasswordVerifier>(
            Assert.IsType<ScimPreparedCredentialChange>(
                    await initial.PrepareAsync(s_scope, s_user, inputs, cancellationToken),
                    exactMatch: false)
                .Verifier,
            exactMatch: false);
    }

    private static async Task<ScimCredentialProcessor> ActivateOfflineServiceAsync(
        RecordingAdapter crypto,
        ScimKdfCapacity capacity,
        CancellationToken cancellationToken
    )
    {
        var service = new ScimCredentialProcessor(
            new ScimPasswordPreparation(),
            new ScimOfflinePasswordPolicy(),
            crypto,
            capacity,
            contextGrant: new ContextGrant());

        await service.ActivateAsync(cancellationToken);

        return service;
    }

    private static JsonElement OfflineContext() => JsonSerializer.SerializeToElement(
        new
        {
            userName = "expected account candidate",
            emails = new[] { new { value = "hidden@private.example" }, new { value = "allowed@example.org" } },
        });

    private static byte[] ExpectedPepperMac()
    {
        byte[] context =
        [
            .. "Doka.Scim.PasswordPepper"u8, 0x01, 0x00, 0x00, 0x00, 0x07, .. "context"u8, 0x00, 0x00, 0x00, 0x05,
            .. "ab"u8, 0x00, .. "cd"u8,
        ];

        return HMACSHA256.HashData(new byte[32], context);
    }

    private static ImmutableArray<ScimWriteOnlyInput> ShortPasswordInputs() => Body("abcd1234")
        .GetWriteOnlyValues();

    private static ScimResourceInput Body(
        string? password
    )
    {
        var fields = new Dictionary<string, object>
        {
            ["schemas"] = new[] { s_user.BaseSchema.Id },
            ["userName"] = "Example",
        };

        if (password is not null)
        {
            fields.Add("password", password);
        }

        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(fields), s_user);
    }

    private sealed record HistoricVerifier(
        ScimCredentialProcessor Reader,
        ScimPasswordVerifier Verifier,
        RotatingPepper Pepper
    );

    private sealed class RotatingPepper : IScimPasswordPepper
    {
        private string _current = "old";
        internal int HistoricReads { get; private set; }

        public ScimPasswordPepperKey Resolve(
            ScimProvisioningScope scope
        ) => new RotatingKey(scope.SourceId, _current);

        public ScimPasswordPepperKey ResolveVersion(
            ScimProvisioningScope scope,
            string contextId,
            string versionedKeyReference
        )
        {
            HistoricReads++;
            if (contextId != scope.SourceId
                || versionedKeyReference != "old")
            {
                throw new InvalidOperationException();
            }

            return new RotatingKey(contextId, versionedKeyReference);
        }

        internal void Rotate() => _current = "new";
    }

    private sealed class RotatingKey : ScimPasswordPepperKey
    {
        public RotatingKey(
            string context,
            string version
        ) : base(context, version) { }

        public override void ComputeMac(
            ReadOnlySpan<byte> message,
            Span<byte> mac
        ) => HMACSHA256.HashData(SHA256.HashData(Encoding.UTF8.GetBytes(VersionedKeyReference)), message, mac);
    }

    private sealed class ContextGrant : IScimPasswordContextGrant
    {
        public bool Allows(
            ScimProvisioningScope scope,
            string path,
            string value
        ) => path == "userName" || value == "allowed@example.org";

        public IReadOnlyList<string> GetServiceNames(
            ScimProvisioningScope scope
        ) => ["Host Service Password"];
    }

    private sealed class TestPepperKey : ScimPasswordPepperKey
    {
        public TestPepperKey(
            string context
        ) : base(context, "immutable-test-key-v1") { }

        public override void ComputeMac(
            ReadOnlySpan<byte> message,
            Span<byte> mac
        ) => HMACSHA256.HashData(new byte[32], message, mac);
    }

    private sealed class HostPolicy : IScimPasswordAssignmentPolicy
    {
        public bool Allows(
            ScimProvisioningScope scope,
            ReadOnlySpan<byte> prepared,
            IReadOnlyList<string> context
        ) => true;
    }

    private sealed class RecordingAdapter : IScimPasswordCryptography
    {
        private readonly Action? _onDerive;

        public RecordingAdapter(
            Action? onDerive = null
        )
        {
            _onDerive = onDerive;
        }

        internal int Calls { get; private set; }

        public void Derive(
            ReadOnlySpan<byte> password,
            ReadOnlySpan<byte> salt,
            int memoryKiB,
            int iterations,
            int lanes,
            Span<byte> tag
        )
        {
            Calls++;
            _onDerive?.Invoke();
            SHA256.HashData(password, tag);
        }
    }
}
