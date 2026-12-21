namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>Checks the option instances the host registered, before a request reads them.</summary>
internal static class ScimHostOptions
{
    private const string PositiveRange = "a positive number";

    // WHY: The deadlines are armed as timers, whose longest supported period is 4294967294 milliseconds.
    // https://learn.microsoft.com/en-us/dotnet/api/system.threading.cancellationtokensource.-ctor
    private const string TimerRange = "more than zero and at most 4294967294 milliseconds";

    // WHY: The handlers read these instances from the request scope and reject a value outside its range with
    // an exception, which would answer every request with status 500 and no SCIM error. The host therefore
    // learns the option, the value and the range while it maps the endpoints. The instances are read through a
    // scope because a host may register one with a scoped lifetime, which the root provider refuses to resolve.
    internal static void Require(
        IServiceProvider services,
        string entryPoint
    )
    {
        var registrations = services.GetRequiredService<IServiceProviderIsService>();
        using var scope = services.CreateScope();
        var check = new Check(entryPoint, registrations, scope.ServiceProvider);
        if (check.Registered<ScimRequestTargetOptions>() is { } target)
        {
            check.Positive(target.MaximumBytes, nameof(ScimRequestTargetOptions), nameof(target.MaximumBytes));
        }

        if (check.Registered<ScimOperationBudgetOptions>() is { } budget)
        {
            check.Timer(budget.Read, nameof(ScimOperationBudgetOptions), nameof(budget.Read));
            check.Timer(budget.Write, nameof(ScimOperationBudgetOptions), nameof(budget.Write));
        }

        if (check.Registered<ScimRequestBodyOptions>() is { } body)
        {
            check.Timer(body.MaximumReceptionTime, nameof(ScimRequestBodyOptions), nameof(body.MaximumReceptionTime));
        }

        if (check.Registered<ScimBulkOptions>() is { } bulk)
        {
            check.Positive(bulk.MaxOperations, nameof(ScimBulkOptions), nameof(bulk.MaxOperations));
            check.Positive(bulk.MaxPayloadBytes, nameof(ScimBulkOptions), nameof(bulk.MaxPayloadBytes));
        }

        // WHY: A host that registers its own coordinator never reads the options of the built-in one.
        if (!registrations.IsService(typeof(IScimAdmissionCoordinator))
            && check.Registered<ScimAdmissionOptions>() is { } admission)
        {
            check.Positive(admission.Capacity, nameof(ScimAdmissionOptions), nameof(admission.Capacity));
            if (admission.QueueCapacity is <= 0)
            {
                throw check.OutsideRange(
                    nameof(ScimAdmissionOptions),
                    nameof(admission.QueueCapacity),
                    admission.QueueCapacity.Value.ToString(CultureInfo.InvariantCulture),
                    "a positive number or no value");
            }

            check.Timer(admission.MaximumWait, nameof(ScimAdmissionOptions), nameof(admission.MaximumWait));
        }

        if (check.Registered<ScimSearchRateOptions>() is { } searchRate)
        {
            check.SearchRate(searchRate);
        }
    }

    private sealed class Check
    {
        private readonly string _entryPoint;
        private readonly IServiceProviderIsService _registrations;
        private readonly IServiceProvider _services;

        internal Check(
            string entryPoint,
            IServiceProviderIsService registrations,
            IServiceProvider services
        )
        {
            _entryPoint = entryPoint;
            _registrations = registrations;
            _services = services;
        }

        internal T? Registered<T>()
            where T : class => _registrations.IsService(typeof(T))
            ? _services.GetService<T>()
            : null;

        internal void Positive(
            int value,
            string options,
            string property
        )
        {
            if (value <= 0)
            {
                throw OutsideRange(options, property, value.ToString(CultureInfo.InvariantCulture), PositiveRange);
            }
        }

        internal void Timer(
            TimeSpan value,
            string options,
            string property
        )
        {
            if (value <= TimeSpan.Zero
                || value.TotalMilliseconds > uint.MaxValue - 1)
            {
                throw OutsideRange(options, property, value.ToString("c", CultureInfo.InvariantCulture), TimerRange);
            }
        }

        internal void SearchRate(
            ScimSearchRateOptions options
        )
        {
            try
            {
                options.Validate();
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException)
            {
                throw new ScimFeatureDiagnostic(
                    "provider",
                    ScimFeatureState.MissingPrerequisite,
                    $"{_entryPoint} found an invalid {nameof(ScimSearchRateOptions)} registration: {error.Message}",
                    "Correct the temporal search policy. AddScimSearchRate applies the same "
                    + "rules when it registers the policy.").ConfigurationError();
            }
        }

        internal InvalidOperationException OutsideRange(
            string options,
            string property,
            string value,
            string range
        ) => new ScimFeatureDiagnostic(
            "provider",
            ScimFeatureState.MissingPrerequisite,
            $"{_entryPoint} found {options}.{property} = {value}, outside the allowed range.",
            $"Set {options}.{property} to {range}.").ConfigurationError();
    }
}
