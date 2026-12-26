namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Validates authorized password assignments and builds the source user's protected verifier.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class ScimCredentialProcessor
{
    private static readonly ScimPasswordProfile s_baseline = new();
    private static readonly ScimPasswordProfile s_highCost = new(65536, 3, 4);
    private readonly ScimKdfCapacity? _capacity;
    private readonly IScimPasswordContextGrant? _contextGrant;
    private readonly IScimPasswordCryptography? _cryptography;
    private readonly IScimPasswordPepper? _pepper;
    private readonly IScimPasswordAssignmentPolicy? _policy;
    private readonly ScimPasswordPreparation _preparation;
    private readonly ScimPasswordProfile _profile;

    private ScimCredentialProcessor()
    {
        _preparation = new ScimPasswordPreparation();
        _profile = new ScimPasswordProfile();
    }

    /// <summary>Binds trusted assignment, cryptography and shared capacity services for this host.</summary>
    public ScimCredentialProcessor(
        ScimPasswordPreparation preparation,
        IScimPasswordAssignmentPolicy policy,
        IScimPasswordCryptography cryptography,
        ScimKdfCapacity capacity,
        IScimPasswordPepper? pepper = null,
        ScimPasswordProfile? profile = null,
        IScimPasswordContextGrant? contextGrant = null
    )
    {
        ArgumentNullException.ThrowIfNull(preparation);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(cryptography);
        ArgumentNullException.ThrowIfNull(capacity);
        _preparation = preparation;
        _policy = policy;
        _cryptography = cryptography;
        _capacity = capacity;
        _pepper = pepper;
        _contextGrant = contextGrant;
        _profile = profile ?? new ScimPasswordProfile();
    }

    /// <summary>
    ///     Gets the policy of a path that runs only after the caller found a configured assignment policy.
    /// </summary>
    private IScimPasswordAssignmentPolicy Policy => _policy
        ?? throw new InvalidOperationException("Password assignment checks run only with a configured policy.");

    /// <summary>Gets the cryptography of a path that runs only after the caller found it configured.</summary>
    private IScimPasswordCryptography Cryptography => _cryptography
        ?? throw new InvalidOperationException("Password hashing runs only with a configured cryptography.");

    internal static ScimCredentialProcessor Unconfigured { get; } = new();

    /// <summary>Starts and awaits the selected policy during its host activation.</summary>
    public Task ActivateAsync(
        CancellationToken cancellationToken
    ) => _policy?.ActivateAsync(cancellationToken) ?? Task.CompletedTask;

    internal Task<ScimPreparedCredentialChange?> PrepareAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimWriteOnlyInput> inputs,
        CancellationToken cancellationToken
    ) => PrepareAsync(scope, type, inputs, default, cancellationToken);

    internal async Task<ScimPreparedCredentialChange?> PrepareAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimWriteOnlyInput> inputs,
        JsonElement effectiveResource,
        CancellationToken cancellationToken
    )
    {
        if (inputs.IsDefaultOrEmpty)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        RequireSupportedInputs(scope, type, inputs);
        var (finalPassword, context) = await AdmitFinalPasswordAsync(
                scope,
                type,
                inputs,
                effectiveResource,
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            if (finalPassword is null)
            {
                return new ScimPreparedCredentialChange(null, inputs, context);
            }

            if (_capacity is null
                || _cryptography is null)
            {
                throw Unavailable();
            }

            await _capacity
                .EnterAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                RequireWriteGrant(scope, type);
                var verifier = await Task

                    // WHY: The awaited task completes only after Derive has returned, or never starts it when
                    // cancellation wins, so the password buffer is disposed after its last use.
                    // ReSharper disable once AccessToDisposedClosure
                    .Run(() => Derive(scope, finalPassword, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);

                return new ScimPreparedCredentialChange(verifier, inputs, context);
            }
            finally
            {
                _capacity.Exit();
            }
        }
        finally
        {
            finalPassword?.Dispose();
        }
    }

    /// <summary>Checks every input in order against the assignment policy and returns the last non-null password,
    /// which the caller disposes, with the context it was compared with; a password admitted before a failure is
    /// disposed here.</summary>
    private async Task<(ScimPreparedPassword? Password, IReadOnlyList<string> Context)> AdmitFinalPasswordAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimWriteOnlyInput> inputs,
        JsonElement effectiveResource,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<string>? context = null;
        ScimPreparedPassword? finalPassword = null;
        var admitted = false;
        try
        {
            // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
            // arrays or spans.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < inputs.Length; index++)
            {
                var item = inputs[index];
                cancellationToken.ThrowIfCancellationRequested();
                finalPassword?.Dispose();
                finalPassword = null;
                var value = item.GetValue();
                if (value.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                if (value.ValueKind != JsonValueKind.String)
                {
                    throw InvalidValue();
                }

                if (_policy is null)
                {
                    throw Unavailable();
                }

                finalPassword = PrepareAssignment(value.GetString(), _policy);
                context ??= await ReadyContextAsync(scope, effectiveResource, _policy, cancellationToken)
                    .ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();
                RequireWriteGrant(scope, type);

                if (!Allows(scope, finalPassword, context))
                {
                    throw InvalidValue();
                }
            }

            admitted = true;

            return (finalPassword, context ?? []);
        }
        finally
        {
            if (!admitted)
            {
                finalPassword?.Dispose();
            }
        }
    }

    private async Task<IReadOnlyList<string>> ReadyContextAsync(
        ScimProvisioningScope scope,
        JsonElement effectiveResource,
        IScimPasswordAssignmentPolicy policy,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await policy
                .WaitUntilReadyAsync(cancellationToken)
                .ConfigureAwait(false);

            return ReleasedContext(scope, effectiveResource);
        }

        // WHY: Host policy exceptions can carry credential material in their messages or inner exceptions,
        // so they are replaced rather than wrapped; after cancellation any failure reports the
        // cancellation.
        catch when (!cancellationToken.IsCancellationRequested)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The configured credential policy could not be initialized.");
        }
        catch
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static void RequireSupportedInputs(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimWriteOnlyInput> inputs
    )
    {
        // WHY: The immutable array is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < inputs.Length; index++)
        {
            var item = inputs[index];
            if (type.BaseSchema.Id != ScimIdentitySchemas.User.Id
                || item.Path != "/password")
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.NotImplemented,
                    null,
                    "A protected attribute processor is required for this resource.");
            }

            RequireWriteGrant(scope, type);
        }
    }

    private ScimPreparedPassword PrepareAssignment(
        string? value,
        IScimPasswordAssignmentPolicy policy
    )
    {
        bool useLengthLimits;
        try
        {
            useLengthLimits = policy.UsesBaselineLengthLimits;
        }

        // WHY: Host policy exceptions can carry credential material in their messages or inner exceptions, so the
        // policy is reported as unavailable without its exception.
        catch
        {
            throw Unavailable();
        }

        var (minimum, maximum) = useLengthLimits
            ? (_profile.MinimumCodePoints, _profile.MaximumCodePoints)
            : (1, int.MaxValue);

        return _preparation.TryPrepareForAssignment(value, minimum, maximum, out var prepared)
            ? prepared
            : throw InvalidValue();
    }

    private bool Allows(
        ScimProvisioningScope scope,
        ScimPreparedPassword value,
        IReadOnlyList<string> context
    )
    {
        try
        {
            return Policy.Allows(scope, value.GetUtf8Bytes(), context);
        }

        // WHY: Host exceptions can carry credential material in their messages or inner exceptions.
        catch
        {
            throw Unavailable();
        }
    }

    private List<string> ReleasedContext(
        ScimProvisioningScope scope,
        JsonElement resource
    )
    {
        var values = new List<string>(_contextGrant?.GetServiceNames(scope) ?? []);
        if (resource.ValueKind == JsonValueKind.Object)
        {
            // WHY: A password equal to the own login name is refused without a grant of the host; only emails and
            // service names can be values the host does not want this decision to reveal.
            if (resource.TryGetProperty(ScimAttributeNames.UserName, out var name)
                && name.ValueKind == JsonValueKind.String
                && name.GetString() is { } userName)
            {
                values.Add(userName);
            }

            if (_contextGrant is not null
                && resource.TryGetProperty(ScimAttributeNames.Emails, out var emails)
                && emails.ValueKind == JsonValueKind.Array)
            {
                foreach (var email in emails.EnumerateArray())
                {
                    if (email.ValueKind == JsonValueKind.Object
                        && email.TryGetProperty(ScimAttributeNames.Value, out var address)
                        && address.ValueKind == JsonValueKind.String
                        && address.GetString() is { } value
                        && _contextGrant.Allows(scope, ScimAttributePaths.EmailsValue, value))
                    {
                        values.Add(value);
                    }
                }
            }
        }

        return values;
    }

    private ScimPasswordVerifier Derive(
        ScimProvisioningScope scope,
        ScimPreparedPassword value,
        CancellationToken cancellationToken
    )
    {
        var salt = RandomNumberGenerator.GetBytes(_profile.SaltBytes);
        var tag = new byte[_profile.TagBytes];
        Span<byte> mac = stackalloc byte[32];
        var completed = false;
        try
        {
            ScimPasswordPepperKey? key = null;
            string? pepperContext = null;
            var input = value.GetUtf8Bytes();
            if (_pepper is not null)
            {
                key = _pepper.Resolve(scope);
                pepperContext = key.ContextFor(scope);
                ScimPepperMessage.Compute(key, pepperContext, input, mac);

                Cryptography.Derive(mac, salt, _profile.MemoryKiB, _profile.Iterations, _profile.Lanes, tag);
            }
            else
            {
                Cryptography.Derive(input, salt, _profile.MemoryKiB, _profile.Iterations, _profile.Lanes, tag);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var verifier = new ScimPasswordVerifier
            {
                RecordVersion = 1,
                Preparation = "OpaqueString-Unicode18-UTF8",
                Algorithm = "argon2id",
                AlgorithmVersion = 19,
                MemoryKiB = _profile.MemoryKiB,
                Iterations = _profile.Iterations,
                Lanes = _profile.Lanes,
                Salt = salt,
                Tag = tag,
                PepperReference = key?.VersionedKeyReference,
                PepperContext = pepperContext,
            };

            completed = true;

            return verifier;
        }

        // WHY: Pepper and cryptography exceptions can carry credential material in their messages or inner exceptions,
        // so they are replaced rather than wrapped; after cancellation any failure reports the cancellation.
        catch when (!cancellationToken.IsCancellationRequested)
        {
            throw Unavailable();
        }
        catch
        {
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(mac);
            if (!completed)
            {
                CryptographicOperations.ZeroMemory(tag);
            }
        }
    }

    internal static void RequireWriteGrant(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        if (!scope.CanWriteField(type.BaseSchema.Id, ScimAttributeNames.Password))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The requested attribute change is not permitted.");
        }
    }

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "Credential processing is temporarily unavailable.");

    private static ScimProtocolException InvalidValue() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "The password does not meet the assignment policy.");
}
