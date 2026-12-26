using System.Collections.Immutable;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAsyncRetentionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_PatchUnderAGrantedManagerDisplay_PersistsTheRevisionAndStatusOfTheResult(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ManagerLab.StartAsync(database, cancellationToken);

        // Act
        await lab.ExecuteAsync();

        // Assert
        var persisted = await lab.ReadOperationAsync();
        Assert.Equal(lab.Employee.Revision + 1, persisted.Revision);
        Assert.Equal(200, persisted.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_AfterTheManagerWasRenamed_ShowsTheCurrentManagerName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ManagerLab.StartAsync(database, cancellationToken);
        await lab.ExecuteAsync();
        await lab.RenameManagerAsync();

        // Act
        var current = await lab.PatchEmployeeAsync();

        // Assert
        Assert.Equal(lab.Employee.Revision + 2, current.Revision);
        Assert.Equal(
            "Later change",
            current
                .Resource
                .GetProperty(ScimAsyncRetentionValues.ManagerLab.Enterprise)
                .GetProperty("manager")
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task FindResultAsync_CompletedOperation_DropsTheRequestAndTheSensitiveCopy(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ManagerLab.StartAsync(database, cancellationToken);
        await lab.ArrangeRenamedAsync();

        // Act
        var terminal = await lab.FindResultAsync();

        // Assert
        Assert.NotNull(terminal);
        Assert.NotNull(terminal.Completed);
        Assert.Empty(terminal.Intent.ProtectedRequest);
        Assert.Null(terminal.Intent.ProtectedSensitiveBody);
    }

    [Theory]
    [DatabaseLines]
    public async Task FindResultAsync_CompletedOperation_KeepsTheHistoricalResultWithTheOriginalManagerName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ManagerLab.StartAsync(database, cancellationToken);
        await lab.ArrangeRenamedAsync();

        // Act
        var terminal = await lab.FindResultAsync();

        // Assert
        using var decoded = lab.Decode(terminal);
        var historical = decoded.RootElement;
        Assert.Equal(
            lab.EmployeeId,
            historical
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "First change",
            historical
                .GetProperty("displayName")
                .GetString());

        var link = historical
            .GetProperty(ScimAsyncRetentionValues.ManagerLab.Enterprise)
            .GetProperty("manager");

        Assert.Equal(
            lab.Reference,
            link
                .GetProperty("$ref")
                .GetString());

        Assert.Equal(
            "Original manager",
            link
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task FindResultAsync_CompletedOperation_KeepsNoPassword(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ManagerLab.StartAsync(database, cancellationToken);
        await lab.ArrangeRenamedAsync();

        // Act
        var terminal = await lab.FindResultAsync();

        // Assert
        using var decoded = lab.Decode(terminal);
        Assert.False(decoded.RootElement.TryGetProperty("password", out _));
        Assert.DoesNotContain(ManagerLab.Credential, decoded.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>
    /// An employee whose manager display is granted, patched through an asynchronous operation, after which the
    /// manager is renamed and the employee patched again.
    /// </summary>
    private sealed class ManagerLab : IAsyncDisposable
    {
        internal const string Credential = "synthetic-credential-0123456789abcdef";

        private readonly CancellationToken _cancellationToken;

        private readonly ScimAdapterHost _host;

        private readonly IDataProtector _protector =
            new ScimRetainedKeyRing().CreateProtector("async-manager-qualification");

        private readonly AsyncServiceScope _services;
        private ScimResourceSnapshot? _employee;

        private ScimProvisioningScope _granted = ScimAsyncRetentionValues.ManagerLab.ManagerScope;
        private ScimAsyncIntent? _intent;
        private string _managerId = string.Empty;

        private ManagerLab(
            ScimAdapterHost host,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _cancellationToken = cancellationToken;
            _services = host.CreateScope();
        }

        internal ScimResourceSnapshot Employee => _employee
            ?? throw new InvalidOperationException("The employee of the lab was not created.");

        internal string EmployeeId => IdOf(Employee);

        internal string Reference => ScimAsyncRetentionValues.ManagerLab.ManagerScope.ServiceBase?.AbsoluteUri
            + "Users/"
            + Uri.EscapeDataString(_managerId);

        private IScimResourceService Writer => _services.ServiceProvider.GetRequiredService<IScimResourceService>();

        private IScimAsyncStore AsyncStore => _services.ServiceProvider.GetRequiredService<IScimAsyncStore>();

        private ScimAsyncIntent Intent => _intent
            ?? throw new InvalidOperationException("The operation of the lab was not accepted.");

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            await _host.DisposeAsync();
        }

        /// <summary>Creates the manager and the employee and accepts the asynchronous patch.</summary>
        internal static async Task<ManagerLab> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
            var lab = new ManagerLab(host, cancellationToken);
            await lab.CreatePeopleAsync();
            lab._intent = new ScimAsyncIntent(
                "4d4d4d4d4d4d4d4d8d4d4d4d4d4d4d4d",
                lab._granted,
                ScimAsyncRetentionValues.ManagerLab.Type.Name,
                "PATCH",
                lab.EmployeeId,

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                lab._protector.Protect("synthetic request"u8.ToArray()))
            {
                CollectionKey = ScimAsyncIntent.CollectionKeyFor(ScimAsyncRetentionValues.ManagerLab.Type),
            };

            await lab.AsyncStore.AcceptAsync(lab.Intent, cancellationToken);

            return lab;
        }

        /// <summary>Executes the accepted patch and keeps the protected result of the snapshot.</summary>
        internal Task ExecuteAsync() => AsyncStore.ExecuteAsync(
            Intent,
            (snapshot, _) =>
            {
                var result = snapshot ?? throw new InvalidOperationException("The patch produced no snapshot.");

                return Task.FromResult(
                    new ScimAsyncTerminal(
                        _protector.Protect(JsonSerializer.SerializeToUtf8Bytes(result.Resource)),
                        200,
                        result.Revision,
                        null) { CollectionKey = Intent.CollectionKey });
            },
            callbackCancellationToken => Writer.PatchAsync(
                _granted,
                ScimAsyncRetentionValues.ManagerLab.Type,
                EmployeeId,
                DisplayName("First change"),
                null,
                callbackCancellationToken),
            _cancellationToken);

        internal Task<ScimResourceSnapshot> RenameManagerAsync() => Writer.PatchAsync(
            ScimAsyncRetentionValues.ManagerLab.ManagerScope,
            ScimAsyncRetentionValues.ManagerLab.Type,
            _managerId,
            DisplayName("Later change"),
            null,
            _cancellationToken);

        internal Task<ScimResourceSnapshot> PatchEmployeeAsync() => Writer.PatchAsync(
            _granted,
            ScimAsyncRetentionValues.ManagerLab.Type,
            EmployeeId,
            DisplayName("Later change"),
            null,
            _cancellationToken);

        internal async Task ArrangeRenamedAsync()
        {
            await ExecuteAsync();
            await RenameManagerAsync();
            await PatchEmployeeAsync();
        }

        internal Task<ScimAsyncRecord?> FindResultAsync() => AsyncStore.FindResultAsync(
            Intent.TransactionId,
            _granted,
            _cancellationToken);

        internal async Task<(long? Revision, int? Status)> ReadOperationAsync()
        {
            var transactionId = Intent.TransactionId;
            var persisted = await _services
                .ServiceProvider
                .GetRequiredService<ScimAdapterContext>()
                .Set<ScimAsyncOperation>()
                .AsNoTracking()
                .Where(item => EF.Property<string>(item, "TransactionId") == transactionId)
                .Select(item => new
                {
                    Revision = EF.Property<long?>(item, "ResourceRevision"),
                    Status = EF.Property<int?>(item, "Status"),
                })
                .SingleAsync(_cancellationToken);

            return (persisted.Revision, persisted.Status);
        }

        /// <summary>Unprotects the historical result of a completed operation.</summary>
        internal JsonDocument Decode(
            ScimAsyncRecord? terminal
        ) => JsonDocument.Parse(
            _protector.Unprotect(
                terminal?.ProtectedResult
                ?? throw new InvalidOperationException("The operation has no protected result.")));

        private static ImmutableArray<ScimPatchOperation> DisplayName(
            string value
        ) => ScimPatchParser.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = ScimAsyncRetentionValues.ManagerLab.PatchSchemas,
                    Operations = new[]
                    {
                        new
                        {
                            op = "replace",
                            path = "displayName",
                            value,
                        },
                    },
                }),
            ScimAsyncRetentionValues.ManagerLab.Type);

        private static string IdOf(
            ScimResourceSnapshot snapshot
        ) => snapshot
                .Resource
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The resource of the lab has no id.");

        private async Task CreatePeopleAsync()
        {
            var manager = await Writer.CreateAsync(
                ScimAsyncRetentionValues.ManagerLab.ManagerScope,
                ScimAsyncRetentionValues.ManagerLab.Type,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(
                        new
                        {
                            schemas = new[] { ScimAsyncRetentionValues.ManagerLab.Type.BaseSchema.Id },
                            userName = "supervisor",
                            displayName = "Original manager",
                        }),
                    ScimAsyncRetentionValues.ManagerLab.Type),
                _cancellationToken);

            _managerId = IdOf(manager);
            var managerId = _managerId;
            _granted = ScimAsyncRetentionValues.ManagerLab.ManagerScope.WithManagerDisplayAccess((resourceType, id, _)
                => Task.FromResult(resourceType == ScimAsyncRetentionValues.ManagerLab.Type && id == managerId));

            var body = new Dictionary<string, object>
            {
                ["schemas"] =
                    new[]
                    {
                        ScimAsyncRetentionValues.ManagerLab.Type.BaseSchema.Id,
                        ScimAsyncRetentionValues.ManagerLab.Enterprise,
                    },
                ["userName"] = "employee",
                ["password"] = Credential,
                [ScimAsyncRetentionValues.ManagerLab.Enterprise] = new
                {
                    manager = new Dictionary<string, string> { ["$ref"] = Reference },
                },
            };

            _employee = await Writer.CreateAsync(
                _granted,
                ScimAsyncRetentionValues.ManagerLab.Type,
                ScimResourceInputValidator.Parse(
                    JsonSerializer.SerializeToUtf8Bytes(body),
                    ScimAsyncRetentionValues.ManagerLab.Type),
                _cancellationToken);
        }
    }
}
