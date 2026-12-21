namespace Doka.AspNetCore.Scim.Admission;

/// <summary>Locates the instance budget or the explicitly installed shared coordinator.</summary>
[PublicAPI]
public static class ScimAdmission
{
    private static readonly ConditionalWeakTable<IHostApplicationLifetime, ScimLocalAdmission> s_hosts = new();

    // WHY: Measured with benchmarks/Doka.Scim.Benchmarks (AwaitAllocationBenchmarks): a result that completes
    // synchronously allocates 72 B as Task and none as ValueTask, while a suspended call allocates more as ValueTask.
    // The provider enters for every request, and the local coordinator completes synchronously whenever a permit is
    // free.
    /// <summary>Reserves capacity for an operation using the authenticated request's host.</summary>
    public static async ValueTask<IScimAdmissionLease> EnterAsync(
        HttpContext http,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(http);

        return await ScimAdmissionGuard
            .EnterAsync(ScimHttpOperationContext.For(http), For(http), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Reads the occupancy of the budget built into the host these services belong to.</summary>
    /// <remarks>
    ///     Pass the application services or any scope of the host. The snapshot counts occupied permits by their
    ///     use and the callers queued for one. It does not show durably accepted asynchronous work that waits for a
    ///     worker; that work holds no permit and is counted by the asynchronous store. A host whose registered
    /// <see cref="IScimAdmissionCoordinator" /> is not a <see cref="ScimLocalAdmission" /> does not use the
    ///     built-in budget, and the method returns null; a host on the shared budget reads the snapshot from its
    ///     shared coordinator instead.
    /// </remarks>
    public static ScimAdmissionSnapshot? GetSnapshot(
        IServiceProvider services
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        return (For(services) as ScimLocalAdmission)?.GetSnapshot();
    }

    internal static IScimAdmissionCoordinator For(
        HttpContext http
    )
    {
        ArgumentNullException.ThrowIfNull(http);
        return For(http.RequestServices);
    }

    internal static IScimAdmissionCoordinator For(
        IServiceProvider services
    )
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.GetService<IScimAdmissionCoordinator>()
            ?? s_hosts.GetValue(
                services.GetRequiredService<IHostApplicationLifetime>(),
                _ => new ScimLocalAdmission(
                    services.GetService<ScimAdmissionOptions>() ?? new ScimAdmissionOptions(),
                    services.GetService<TimeProvider>() ?? TimeProvider.System));
    }
}
