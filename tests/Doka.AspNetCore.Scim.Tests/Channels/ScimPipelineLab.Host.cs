using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>The formats of the tested channels and the host conditions every kind of input shares.</summary>
internal sealed partial class ScimPipelineLab
{
    private const string BadgeSchema = "urn:example:pipeline:badge";

    /// <summary>Gets the clock of the host, which a test moves forward to exhaust an operation budget.</summary>
    internal ScimJumpClock Clock => _units.Clock;

    /// <summary>Makes the admission coordinator of the host fail to confirm capacity.</summary>
    internal void FailAdmission() => _units.Admission.Failing = true;

    /// <summary>Leaves an unsaved change of the host's data context beside each later operation.</summary>
    internal void LeaveUnsavedHostChanges() => _units.Unsaved = true;

    private static ScimImportField Field(
        string[] source,
        string attribute,
        string? child = null
    ) => new(source, new ScimFilterPath(null, attribute, child));

    private static ScimFileChannel File(
        ScimResourceTypeDefinition type
    ) => new(
        FileChannel,
        new ScimFileResource(
            new ScimImportMap(
                type,
                [
                    Field(["login"], "userName"), Field(["display"], "displayName"),
                    Field(["first"], "name", "givenName"),
                ]),
            ["personnelNumber"]),
        ScimSourceRemoval.Deactivate);

    private static ScimRestChannelOptions RestChannel(
        ScimResourceTypeDefinition type
    ) => new(
        "hr",
        new ScimRestResource(
            new ScimImportMap(
                type,
                [
                    Field(["personnelNumber"], "externalId"),
                    Field(["login"], "userName"),
                    Field(["display"], "displayName"),
                    Field(["name", "first"], "name", "givenName"),
                ]),
            ["personnelNumber"],
            new ScimFilterPath(null, "externalId", null)),
        null);

    /// <summary>
    ///     The clock, the admission coordinator and the host's unit of work that every channel meets alike.
    /// </summary>
    private sealed class HostUnits : IStartupFilter
    {
        internal ScimJumpClock Clock { get; } = new();

        internal SwitchableAdmission Admission { get; } = new();

        internal bool Unsaved { get; set; }

        public Action<IApplicationBuilder> Configure(
            Action<IApplicationBuilder> next
        ) => app =>
        {
            app.Use(async (http, request) =>
            {
                await EnterAsync(http.RequestServices, http.RequestAborted);
                await request(http);
            });

            next(app);
        };

        internal void Register(
            IServiceCollection services
        ) => services
            .AddSingleton<TimeProvider>(Clock)
            .AddSingleton(new ScimOperationBudgetOptions())
            .AddSingleton<IScimAdmissionCoordinator>(Admission)
            .AddSingleton<IStartupFilter>(this);

        /// <summary>
        ///     Leaves an unsaved change in the host's data context of the scope when the lab asks for one.
        /// </summary>
        /// <remarks>
        ///     WHY: An open transaction of the host would also hold the SQLite file against the key searches of REST
        ///     and of the file run; an unsaved change meets the same refusal without a lock.
        /// </remarks>
        internal async Task EnterAsync(
            IServiceProvider services,
            CancellationToken cancellationToken
        )
        {
            if (!Unsaved)
            {
                return;
            }

            var data = ScimProviderTestHost.HostData(services);
            var row = await data
                .Set<ScimResourceRecord>()
                .FirstAsync(cancellationToken);

            data.Entry(row)
                .State = EntityState.Modified;
        }
    }

    /// <summary>The built-in budget, or a coordination store that cannot be reached.</summary>
    private sealed class SwitchableAdmission : IScimAdmissionCoordinator
    {
        private readonly ScimLocalAdmission _local = new(new ScimAdmissionOptions(), TimeProvider.System);

        internal bool Failing { get; set; }

        public ValueTask<IScimAdmissionLease> EnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => Failing
            ? throw Unreachable()
            : _local.EnterAsync(use, cancellationToken);

        public ValueTask<IScimAdmissionLease?> TryEnterAsync(
            ScimAdmissionUse use,
            CancellationToken cancellationToken
        ) => Failing
            ? throw Unreachable()
            : _local.TryEnterAsync(use, cancellationToken);

        private static InvalidOperationException Unreachable() => new("The coordination store is unreachable.");
    }
}
