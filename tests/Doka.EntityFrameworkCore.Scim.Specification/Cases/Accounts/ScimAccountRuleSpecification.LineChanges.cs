using Doka.Scim.Protocol.Accounts;
using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    private sealed partial class AccountLine
    {
        private EfScimManagementRecovery<AppDb> Recovery
            => new(Store, Services.GetServices<IScimRecoveryArea<AppDb>>());

        internal async Task<string> CreateUserAsync(
            ScimProvisioningScope scope,
            bool? active,
            string account = Alice,
            string? displayName = null
        )
        {
            Host.Next = account;

            return (await Store.CreateUserAsync(
                scope,
                new ScimUserCreate(account, DisplayName: displayName, Active: active),
                TestCancellationToken)).Id;
        }

        internal Task<ScimResourceSnapshot> SetActiveAsync(
            ScimProvisioningScope scope,
            string user,
            bool? active,
            string? displayName = null
        ) => ReplaceAsync(Store, scope, ScimIdentityResourceTypes.User, user, User("user", active, displayName));

        internal Task<ScimResourceSnapshot> SetMembersAsync(
            ScimProvisioningScope scope,
            string group,
            string name,
            params string[] members
        ) => ScimAccountRuleSpecification<TServer>.SetMembersAsync(Store, scope, group, name, members);

        /// <summary>Creates a group through the registered mappings.</summary>
        internal async Task<string> CreateMappedGroupAsync(
            ScimProvisioningScope scope,
            string name
        ) => (await Store.CreateGroupAsync(scope, new ScimGroupCreate(name), TestCancellationToken)).Id;

        internal Task DeleteGroupAsync(
            ScimProvisioningScope scope,
            string group
        ) => Store.DeleteAsync(scope, ScimIdentityResourceTypes.Group, group, null, TestCancellationToken);

        internal async Task AddLocalRoleMemberAsync(
            string role
        )
        {
            await using var db = OpenStore();
            db.RoleMembers.Add(new AppRoleMember { RoleKey = role });
            await db.SaveChangesAsync(TestCancellationToken);
        }

        internal Task<ScimResourceSnapshot> PatchUserAsync(
            ScimProvisioningScope scope,
            string user,
            string operations
        ) => Store.PatchAsync(
            scope,
            ScimIdentityResourceTypes.User,
            user,
            Patch(operations),
            null,
            TestCancellationToken);

        /// <summary>Tells whether the stored user carries the active attribute.</summary>
        internal async Task<bool> HasActiveAsync(
            ScimProvisioningScope scope,
            string user
        ) => (await Store.GetAsync(scope, ScimIdentityResourceTypes.User, user, TestCancellationToken)
                ?? throw new InvalidOperationException("The arranged user is missing.")).Resource
            .TryGetProperty(ScimAttributeNames.Active, out _);

        /// <summary>Removes the change journal and the finished deliveries, as an expired retention does.</summary>
        internal async Task PurgeHistoryAsync()
        {
            await using var db = OpenStore();
            await db
                .Set<ScimJournalEntry>()
                .ExecuteDeleteAsync(TestCancellationToken);

            await db
                .Set<ScimDeliveryMessage>()
                .Where(row => row.State == ScimDeliveryState.Confirmed)
                .ExecuteDeleteAsync(TestCancellationToken);
        }

        internal Task DeleteUserAsync(
            ScimProvisioningScope scope,
            string user
        ) => Store.DeleteAsync(scope, ScimIdentityResourceTypes.User, user, null, TestCancellationToken);

        internal async Task<ScimAccountLinkState> InspectAsync(
            ScimProvisioningScope scope,
            string user
        ) => await Admin.InspectAsync(scope, "app", user, TestCancellationToken)
            ?? throw new InvalidOperationException("The user has no account link.");

        internal async Task DetachAsync(
            ScimProvisioningScope scope,
            string user
        ) => await Admin.DetachAsync(
            scope,
            "app",
            user,
            (await InspectAsync(scope, user)).Revision,
            TestCancellationToken);

        internal async Task LinkAsync(
            ScimProvisioningScope scope,
            string user,
            string account = Alice
        ) => await Admin.LinkAsync(
            scope,
            "app",
            user,
            Identity(account),
            (await InspectAsync(scope, user)).Revision,
            TestCancellationToken);

        internal async Task OverrideStatusAsync(
            bool? value,
            string account = Alice
        ) => await Admin.SetStatusOverrideAsync(
            Hr,
            "app",
            Identity(account),
            value,
            await TargetRevisionAsync(account),
            null,
            TestCancellationToken);

        internal async Task OverrideFieldAsync(
            ScimLocalOverride<JsonElement> value,
            string field = nameof(AppAccount.Name)
        ) => await Admin.SetProfileOverrideAsync(
            Hr,
            "app",
            Identity(Alice),
            field,
            value,
            await TargetRevisionAsync(Alice),
            TestCancellationToken);

        internal async Task ReconcileAsync(
            string account = Alice
        ) => await Admin.ReconcileAsync(
            Hr,
            "app",
            Identity(account),
            await TargetRevisionAsync(account),
            TestCancellationToken);

        /// <summary>Accepts the resumption of one target and returns the operation that advances it.</summary>
        internal async Task<Guid> AcceptAsync(
            ScimProvisioningScope scope,
            ScimResumeTarget target
        )
        {
            var intent = new ScimResumeIntent(Guid.NewGuid(), "restore", [target]);
            await Recovery.AcceptAsync(scope, intent, TestCancellationToken);

            return intent.OperationId;
        }

        internal Task<ScimResumeProgress> AdvanceOnceAsync(
            ScimProvisioningScope scope,
            Guid operation,
            ScimResumeTarget target
        ) => Recovery.AdvanceAsync(scope, operation, target, TestCancellationToken);

        /// <summary>Advances an accepted resumption until it confirms or names its blocker.</summary>
        internal async Task<ScimResumeProgress> AdvanceAsync(
            ScimProvisioningScope scope,
            Guid operation,
            ScimResumeTarget target
        )
        {
            var progress = await Recovery.AdvanceAsync(scope, operation, target, TestCancellationToken);
            if (progress.State == ScimResumeState.AwaitingProjection)
            {
                await SettleAsync();
                progress = await Recovery.AdvanceAsync(scope, operation, target, TestCancellationToken);
            }

            return progress;
        }

        internal async Task<ScimResumeTarget> ResumptionAsync(
            ScimProvisioningScope scope,
            string user
        ) => ScimAccountRecoveryTargets.ResumeLink("app", user, await InspectAsync(scope, user));

        /// <summary>Resumes the detached link of the user to its earlier account.</summary>
        internal async Task<ScimResumeProgress> ResumeAsync(
            ScimProvisioningScope scope,
            string user
        )
        {
            var target = await ResumptionAsync(scope, user);

            return await AdvanceAsync(scope, await AcceptAsync(scope, target), target);
        }
    }
}
