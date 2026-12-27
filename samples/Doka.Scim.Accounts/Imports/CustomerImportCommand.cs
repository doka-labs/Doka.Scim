using System.Globalization;
using System.IO;
using System.Security.Claims;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Channels;
using Doka.Tabular;
using Doka.Tabular.Csv;

namespace Doka.Scim.Accounts.Imports;

/// <summary>
///     Runs the customer files of the sample: the directory JSON file as the main source and the personnel CSV file
///     as an extra source that patches only the locale.
/// </summary>
internal static class CustomerImportCommand
{
    private const string DirectoryChannel = "directory-file";
    private const string PersonnelChannel = "personnel-file";

    private const string Scheme = "scheduler";
    private const string JobClaim = "job";

    private static readonly ScimResourceCatalog s_catalog = new([ScimIdentityResourceTypes.User]);

    internal static async Task<int> RunAsync(
        string[] args,
        CancellationToken cancellationToken
    )
    {
        if (args is not (["import-init"] or ["import-json" or "import-csv", "complete" or "changes", _]))
        {
            await Console.Error.WriteLineAsync(
                "Expected import-init, import-json complete|changes <file> or import-csv complete|changes <file>.");

            return 2;
        }

        await using var services = CreateServices();
        await using var scope = services.CreateAsyncScope();
        if (args[0] == "import-init")
        {
            await scope
                .ServiceProvider
                .GetRequiredService<AccountContext>()
                .Database
                .MigrateAsync(cancellationToken);

            Console.WriteLine("Initialized account import database.");

            return 0;
        }

        var json = args[0] == "import-json";
        var snapshot = await ReadAsync(json, args[^1], cancellationToken);
        if (snapshot is null)
        {
            await Console.Error.WriteLineAsync("The import file could not be read.");

            return 1;
        }

        var host = new ScimFileRunHost(
            Caller(
                json
                    ? DirectoryChannel
                    : PersonnelChannel),
            scope.ServiceProvider,
            s_catalog,
            new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System));

        var report = await (json
            ? Directory()
            : Personnel()).RunAsync(
            host,
            snapshot,
            args[1] == "complete"
                ? ScimSourceSyncMode.Complete
                : ScimSourceSyncMode.Changes,
            cancellationToken);

        return Print(report);
    }

    /// <summary>
    ///     The directory file creates, replaces and removes Users; its personnel number becomes externalId.
    /// </summary>
    private static ScimFileChannel Directory() => new(
        DirectoryChannel,
        new ScimFileResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.User,
                [
                    new ScimImportField(["account", "login"], new ScimFilterPath(null, "userName", null)),
                    new ScimImportField(["label"], new ScimFilterPath(null, "displayName", null)),
                ]),
            ["personnelNumber"]),
        ScimSourceRemoval.Deactivate);

    /// <summary>The personnel file patches only the locale of the User its personnel number selects.</summary>
    private static ScimFileChannel Personnel() => new(
        PersonnelChannel,
        new ScimFileResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.User,
                [new ScimImportField(["locale"], new ScimFilterPath(null, "locale", null))]),
            ["number"]),
        ScimSourceRemoval.Deactivate);

    private static async Task<ScimSourceSnapshot?> ReadAsync(
        bool json,
        string path,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (json)
            {
                var bytes = await File.ReadAllBytesAsync(path, cancellationToken);

                return new ScimSourceSnapshot(ScimSourceRow.ReadJsonArray(bytes), []);
            }

            await using var input = File.OpenRead(path);
            var rows = await ScimCsvSource.ReadAsync(
                new CsvFormat(new CsvFormatOptions()),
                input,
                TabularMap
                    .For<PersonnelRow>()
                    .Column(row => row.Number, index: 0)
                    .Column(row => row.Locale, index: 1)
                    .Build(),
                row => JsonSerializer.SerializeToElement(
                    new
                    {
                        number = row.Number,
                        locale = row.Locale,
                    }),
                cancellationToken);

            return new ScimSourceSnapshot(rows.Rows, []) { UnreadUsers = rows.Unread };
        }
        catch (Exception error) when (error is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or ScimProtocolException)
        {
            return null;
        }
    }

    private static int Print(
        ScimSourceSyncReport report
    )
    {
        foreach (var result in report.Results)
        {
            var position = result.Position?.ToString(CultureInfo.InvariantCulture) ?? "-";
            Console.WriteLine($"{result.Kind} {position}: {result.Outcome}");
        }

        if (report.Blocked)
        {
            Console.WriteLine($"Blocked: {report.PlannedUserRemovals} planned removals; nothing was written.");
        }

        foreach (var removal in report.FieldRemovals)
        {
            Console.WriteLine(
                $"{removal.Kind} {removal.Field}: {removal.Planned} of {removal.Carriers} values to clear"
                + (removal.Exceeded
                    ? ", more than the field safeguard allows"
                    : string.Empty));
        }

        return !report.Blocked
            && report.Results.All(result => result.Outcome is not (ScimSourceSyncOutcome.InvalidRow
                or ScimSourceSyncOutcome.Unreadable
                or ScimSourceSyncOutcome.MissingKey
                or ScimSourceSyncOutcome.DuplicateKey
                or ScimSourceSyncOutcome.AmbiguousTarget
                or ScimSourceSyncOutcome.MissingMember
                or ScimSourceSyncOutcome.MissingTarget
                or ScimSourceSyncOutcome.Denied
                or ScimSourceSyncOutcome.Conflict))
                ? 0
                : 1;
    }

    private static ServiceProvider CreateServices()
    {
        var database = Environment.GetEnvironmentVariable("SCIM_DEMO_DATABASE")
            ?? throw new InvalidOperationException("Set SCIM_DEMO_DATABASE.");

        var services = new ServiceCollection();
        services.AddDbContext<AccountContext>(options => options.UseScimMySql(
            database,
            AccountQuickstart.TablePrefix,
            DemoServer.Version));

        services.AddScimResourceStore<AccountContext>();
        services.AddSingleton<IScimProvisioningAccessResolver, FileAccess>();
        services.AddScimChannels(
            s_catalog,
            channels => channels
                .Add(
                    new ScimChannel(
                        DirectoryChannel,
                        ScimChannelKind.File,
                        ScimChannelOperations.Read
                        | ScimChannelOperations.Create
                        | ScimChannelOperations.Replace
                        | ScimChannelOperations.Patch,
                        [ScimChannelCallerMatch.ByScheme(Scheme, JobClaim, DirectoryChannel)],
                        [
                            new ScimChannelResourceGrant(
                                "User",
                                ["externalId", "userName", "displayName", "active"],
                                ["externalId", "userName", "displayName", "active"]),
                        ])
                    {
                        TenantId = AccountQuickstart.Tenant,
                    })
                .Add(
                    new ScimChannel(
                        PersonnelChannel,
                        ScimChannelKind.File,
                        ScimChannelOperations.Read | ScimChannelOperations.Patch,
                        [ScimChannelCallerMatch.ByScheme(Scheme, JobClaim, PersonnelChannel)],
                        [new ScimChannelResourceGrant("User", ["externalId", "locale"], ["locale"])])
                    {
                        TenantId = AccountQuickstart.Tenant,
                    }));

        return services.BuildServiceProvider();
    }

    private static ClaimsPrincipal Caller(
        string channel
    ) => new(new ClaimsIdentity([new Claim(JobClaim, channel)], Scheme));

    /// <summary>Lets both file jobs of the local scheduler work on the one inventory of the tenant.</summary>
    private sealed class FileAccess : IScimProvisioningAccessResolver
    {
        private static readonly Uri s_service = new("https://accounts.example/scim/v2/");

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(
            caller.FindFirst(JobClaim)
                ?.Value is DirectoryChannel or PersonnelChannel
                ? new ScimProvisioningAccess(
                    new ScimProvisioningScope(
                        AccountQuickstart.Tenant,
                        AccountQuickstart.Source,
                        AccountQuickstart.Actor),
                    s_service,
                    _ => true,
                    (_, _) => true,
                    (_, _) => true)
                : null);
    }

    // WHY: The tabular reader creates the rows of the personnel file through the column map.
    [UsedImplicitly]
    private sealed record PersonnelRow(
        string Number,
        string Locale
    );
}
