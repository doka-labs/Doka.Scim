using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceCreatorSpecification<TServer>
{
    private enum RetirementStage
    {
        Created,
        CreatorGranted,
        AdministrativeRead,
        Verified,
        Retired,
        RetiredTwice,
        ReadWithdrawn,
        CreatorPaused,
        Corrected,
        CreatorResumed,
        Patched,
        AdministrativeReplace,
        BasesGranted,
        ReadBasisWithdrawn,
    }

    /// <summary>
    /// A device created for subject fixture by the owner; every stage moves the grants of the peer, the creator
    /// lifecycle or the administrative bases one step further.
    /// </summary>
    private sealed class Retirement : IAsyncDisposable
    {
        private readonly bool _endpoint;
        private readonly DeviceRig _rig;
        private readonly AsyncServiceScope _view;
        private RetirementStage _stage = RetirementStage.Created;

        private Retirement(
            DeviceRig rig,
            bool endpoint
        )
        {
            _rig = rig;
            _endpoint = endpoint;
            _view = rig.Provider.CreateAsyncScope();
            Fresh = rig.Provider.CreateAsyncScope();
            Type = DeviceType(endpoint);
            Input = DeviceInput(Type, endpoint, "host");
            Db = _view.ServiceProvider.GetRequiredService<Host>();
            Store = _view.ServiceProvider.GetRequiredService<IScimResourceService>();
            Grants = _view.ServiceProvider.GetRequiredService<ScimDeviceAdministration<Host>>();
            Bindings = _view.ServiceProvider.GetRequiredService<IScimSubjectCreationStore>();
        }

        internal Authority Authority => _rig.Authority;

        private AsyncServiceScope Fresh { get; }

        internal IScimResourceService Current => Fresh.ServiceProvider.GetRequiredService<IScimResourceService>();

        internal ScimResourceTypeDefinition Type { get; }

        private ScimResourceInput Input { get; }

        internal Host Db { get; }

        internal IScimResourceService Store { get; }

        internal ScimDeviceAdministration<Host> Grants { get; }

        internal IScimSubjectCreationStore Bindings { get; }

        internal long ResourceRevision { get; private set; }

        internal string Id { get; private set; } = string.Empty;

        internal long Revision { get; private set; }

        internal long PatchedRevision { get; private set; }

        private long BasisRevision { get; set; }

        internal ScimDeviceCreatorDecision Decision { get; } = new(
            "owner",
            "stable-1",
            0,
            10,
            true,
            "retired",
            "v4");

        internal ScimDeviceCreatorDecision Correction => Decision with
        {
            ExpectedRevision = 10,
            Revision = 14,
            Evidence = "corrected",
            PermanentlyRetired = false,
        };

        public async ValueTask DisposeAsync()
        {
            await Fresh.DisposeAsync();
            await _view.DisposeAsync();
            await _rig.DisposeAsync();
        }

        internal static async Task<Retirement> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel,
            bool endpoint,
            bool withLifecycle = true
        )
        {
            var rig = await DeviceRig.StartAsync(
                server,
                databaseLevel,
                efLevel,
                "Grant_",
                withLifecycle: withLifecycle);

            var retirement = new Retirement(rig, endpoint);
            var resource = await retirement.Bindings.CreateForSubjectAsync(
                ScimDeviceCreatorValues.Owner,
                "fixture",
                retirement.Type,
                retirement.Input,
                TestCancellationToken);

            retirement.Id = IdOf(resource);
            retirement.ResourceRevision = resource.Revision;

            return retirement;
        }

        /// <summary>Moves the device through every stage up to and including the given one.</summary>
        internal async Task ArrangeAsync(
            RetirementStage reached
        )
        {
            while (_stage < reached)
            {
                _stage++;
                await EnterAsync(_stage);
            }
        }

        internal Task<long> ManageAsync(
            ScimProvisioningScope issuer,
            ScimDeviceDelegatedOperations operations,
            bool paused = false
        ) => Grants.ChangeAsync(
            issuer,
            Type,
            Id,
            ScimDeviceCreatorValues.Peer.ActorId,
            operations,
            paused,
            Revision,
            "ticket",
            "v1",
            TestCancellationToken);

        private Task<long> NameAsync(
            string basis,
            ScimDeviceDelegatedOperations operations
        ) => Grants.ChangeAdministrativeBasisAsync(
            ScimDeviceCreatorValues.Admin,
            Type,
            Id,
            ScimDeviceCreatorValues.Retirement.Other.ActorId,
            basis,
            operations,
            false,
            BasisRevision,
            "ticket",
            "v2",
            TestCancellationToken);

        internal Task<ScimResourceSnapshot> ReplaceAsync(
            IScimResourceService store,
            ScimProvisioningScope scope
        ) => store.ReplaceAsync(scope, Type, Id, Input, null, TestCancellationToken);

        internal Task<ScimResourceSnapshot> PatchAsync() => Current.PatchAsync(
            ScimDeviceCreatorValues.Peer,
            Type,
            Id,
            ScimPatchParser.Parse(
                Encoding.UTF8.GetBytes(
                    _endpoint
                        ? """
                        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                         "Operations":[{"op":"replace","path":"applicationName","value":"renamed"}]}
                        """
                        : """
                        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                         "Operations":[{"op":"replace","path":"active","value":false}]}
                        """),
                Type),
            null,
            TestCancellationToken);

        // WHY: Each stage reaches the state the next one needs: grant revisions chain and the reconciliations expect
        // the creator revision the previous one left.
        private async Task EnterAsync(
            RetirementStage stage
        )
        {
            switch (stage)
            {
                case RetirementStage.CreatorGranted:
                    Revision = await ManageAsync(
                        ScimDeviceCreatorValues.Owner,
                        ScimDeviceDelegatedOperations.Read | ScimDeviceDelegatedOperations.Replace);

                    break;
                case RetirementStage.AdministrativeRead:
                    Revision = await ManageAsync(ScimDeviceCreatorValues.Admin, ScimDeviceDelegatedOperations.Read);
                    break;
                case RetirementStage.Verified:
                    Authority.Verified = Decision;
                    break;
                case RetirementStage.Retired:
                    await Grants.ReconcileCreatorAsync(ScimDeviceCreatorValues.Admin, Decision, TestCancellationToken);
                    Revision++;
                    break;
                case RetirementStage.RetiredTwice:
                    await Grants.ReconcileCreatorAsync(ScimDeviceCreatorValues.Admin, Decision, TestCancellationToken);
                    break;
                case RetirementStage.ReadWithdrawn:
                    Revision = await ManageAsync(ScimDeviceCreatorValues.Admin, ScimDeviceDelegatedOperations.None);
                    break;
                case RetirementStage.CreatorPaused:
                    Revision = await ManageAsync(
                        ScimDeviceCreatorValues.Owner,
                        ScimDeviceDelegatedOperations.Read | ScimDeviceDelegatedOperations.Patch,
                        paused: true);

                    break;
                case RetirementStage.Corrected:
                    Authority.Verified = Correction;
                    await Grants.ReconcileCreatorAsync(
                        ScimDeviceCreatorValues.Admin,
                        Correction,
                        TestCancellationToken);

                    break;
                case RetirementStage.CreatorResumed:
                    Revision = await ManageAsync(
                        ScimDeviceCreatorValues.Owner,
                        ScimDeviceDelegatedOperations.Read | ScimDeviceDelegatedOperations.Patch);

                    break;
                case RetirementStage.Patched:
                    PatchedRevision = (await PatchAsync()).Revision;
                    break;
                case RetirementStage.AdministrativeReplace:
                    Revision = await ManageAsync(ScimDeviceCreatorValues.Admin, ScimDeviceDelegatedOperations.Replace);
                    break;
                case RetirementStage.BasesGranted:
                    BasisRevision = await NameAsync("service-desk", ScimDeviceDelegatedOperations.Read);
                    BasisRevision = await NameAsync("maintenance", ScimDeviceDelegatedOperations.Replace);
                    break;
                case RetirementStage.ReadBasisWithdrawn:
                    BasisRevision = await NameAsync("service-desk", ScimDeviceDelegatedOperations.None);
                    break;
                case RetirementStage.Created:
                default:
                    throw new InvalidOperationException("The stage has no transition.");
            }
        }
    }
}
