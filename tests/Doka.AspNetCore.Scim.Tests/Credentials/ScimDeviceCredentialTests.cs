using System.Collections.Immutable;
using Doka.AspNetCore.Scim.Credentials;
using Doka.Scim.Protocol.Credentials;
using Doka.Scim.Protocol.Patch;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    private const string Dpp = "urn:ietf:params:scim:schemas:extension:dpp:2.0:Device";
    private const string Fdo = "urn:ietf:params:scim:schemas:extension:fido-device-onboard:2.0:Device";
    private const string Ble = "urn:ietf:params:scim:schemas:extension:ble:2.0:Device";
    private const string PassKey = ScimSchemaUris.PairingPassKey;
    private const string Bootstrap = "MDkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDIgADURzxmttZoIRIPWGoQMV00XHWCAQIhXruVWOz0NjlkIA=";
    private const string FirstVoucher = "-----BEGIN OWNERSHIP VOUCHER-----\nAQID\n-----END OWNERSHIP VOUCHER-----";
    private const string SecondVoucher = "-----BEGIN OWNERSHIP VOUCHER-----\nBAUG\n-----END OWNERSHIP VOUCHER-----";
    private static readonly string[] s_bluetoothVersions = ["5.2"];
    private static readonly ScimResourceTypeDefinition s_type = ScimDeviceResourceTypes.Device;
    private static readonly ScimProvisioningScope s_scope = new("tenant", "network", "operator");

    private static ScimDeviceCredentialProtection Protection() => new(new EphemeralDataProtectionProvider());

    private static EfScimStore<DbContext> Store(
        DbContext db,
        IScimDeviceCredentialProtection protection
    ) => Store(db, new ScimDeviceCredentialStore(protection));

    private static EfScimStore<DbContext> DisclosingStore(
        DbContext db,
        IScimDeviceCredentialProtection protection
    ) => Store(db, new ScimDeviceCredentialStore(protection, disclosure: new CredentialReader()));

    private static EfScimStore<DbContext> Store(
        DbContext db,
        ScimDeviceCredentialStore credentials
    ) => new(
        db,
        new ScimUserNamePreparation(),
        TimeProvider.System,
        [],
        devices: credentials,
        dataProtection: new EphemeralDataProtectionProvider());

    private static ScimResourceInput Body(
        string extension,
        object value,
        ScimResourceTypeDefinition? type = null
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { s_type.BaseSchema.Id, extension },
                ["active"] = true,
                [extension] = value,
            }),
        type ?? s_type);

    private static ScimResourceInput BluetoothDevice(
        string macAddress,
        string method,
        object pairing
    ) => Body(
        Ble,
        new Dictionary<string, object>
        {
            ["deviceMacAddress"] = macAddress,
            ["pairingMethods"] = new[] { method },
            ["versionSupport"] = s_bluetoothVersions,
            [method] = pairing,
        });

    private static ImmutableArray<ScimPatchOperation> Operations(
        string operations,
        ScimResourceTypeDefinition type
    ) => ScimPatchParser.Parse(
        Encoding.UTF8.GetBytes(
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operations}}]}
            """),
        type);

    private static Task<List<ScimDeviceCredentialRecord>> SealedRowsAsync(
        DbContext db,
        CancellationToken cancellationToken
    ) => db
        .Set<ScimDeviceCredentialRecord>()
        .AsNoTracking()
        .ToListAsync(cancellationToken);

    private static async Task<byte[]> CiphertextAsync(
        DbContext db,
        CancellationToken cancellationToken
    ) => (await db
        .Set<ScimDeviceCredentialRecord>()
        .AsNoTracking()
        .SingleAsync(cancellationToken)).Ciphertext;

    private sealed class OwnerAccess : IScimProvisioningAccessResolver
    {
        private static readonly Uri s_serviceBase = new("https://fdo.example");

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimProvisioningAccess?>(
            new ScimProvisioningAccess(s_scope, s_serviceBase, _ => true, (_, _) => true, (_, _) => true));
    }

    private sealed class QueryGrant : IScimDeviceCredentialDisclosure
    {
        private readonly Func<string>? _revision;

        public QueryGrant(
            Func<string>? revision = null
        )
        {
            _revision = revision;
        }

        public string GetRevision(
            ScimProvisioningScope scope
        ) => _revision?.Invoke() ?? "fixture-policy-v1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => false;

        public bool CanQuery(
            ScimProvisioningScope scope,
            string schemaId,
            string attribute,
            IReadOnlyCollection<string>? allowedIds
        ) => scope.SourceId == s_scope.SourceId
            && scope.ActorId == s_scope.ActorId
            && (schemaId, attribute) is (ScimSchemaUris.PairingPassKey, "key") or (OutOfBand, "confirmationNumber");
    }

    private sealed class CredentialDenial : IScimDeviceCredentialDisclosure
    {
        public string GetRevision(
            ScimProvisioningScope scope
        ) => "fixture-policy-v1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => false;
    }

    private sealed class CredentialReader : IScimDeviceCredentialDisclosure
    {
        public string GetRevision(
            ScimProvisioningScope scope
        ) => "fixture-policy-v1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => scope.ActorId == s_scope.ActorId;
    }

    private sealed class TestOwner : IScimFdoOwner
    {
        private readonly string _expectedType;

        public TestOwner(
            string expectedType
        )
        {
            _expectedType = expectedType;
        }

        internal string? Voucher { get; private set; }
        public bool CanRepeatUnknown => true;

        public Task<bool> IsAuthorizedAsync(
            ScimTargetOperation operation,
            CancellationToken cancellationToken
        ) => Task.FromResult(
            operation.Target == "configured-owner"
            && operation.ResourceType == _expectedType
            && operation.Generation == 1);

        public Task<ScimFdoOwnerResult> ImportAsync(
            ScimTargetOperation operation,
            ReadOnlyMemory<byte> voucherPem,
            CancellationToken cancellationToken
        )
        {
            Voucher = Encoding.UTF8.GetString(voucherPem.Span);

            return Task.FromResult(
                new ScimFdoOwnerResult(
                    ScimTargetOutcome.Confirmed,
                    new ScimVerifiedTargetEffect(operation.MessageId, operation.Sequence, Guid.NewGuid())));
        }
    }
}
