using Doka.Scim.Protocol.Mapping;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountRuleSpecification<TServer>
{
    private sealed partial class AccountLine
    {
        /// <summary>Lists the stored right contributions of every link, one entry per contribution.</summary>
        internal async Task<string[]> ContributionsAsync() => await Db
            .Set<ScimAccountRight>()
            .AsNoTracking()
            .OrderBy(row => row.Right)
            .Select(row => row.Right)
            .ToArrayAsync(TestCancellationToken);

        internal Task<int> CountJournalAsync() => Db
            .Set<ScimJournalEntry>()
            .CountAsync(TestCancellationToken);

        internal async Task<string> ReadUserTextAsync(
            ScimProvisioningScope scope,
            string user
        ) => (await Store.GetAsync(scope, ScimIdentityResourceTypes.User, user, TestCancellationToken)
            ?? throw new InvalidOperationException("The arranged user is missing.")).Resource.GetRawText();

        /// <summary>Joins every stored column of the journal.</summary>
        internal async Task<string> ReadJournalTextAsync() => string.Join(
            '\n',
            (await Db
                .Set<ScimJournalEntry>()
                .AsNoTracking()
                .ToListAsync(TestCancellationToken))
            .SelectMany(row => Db.Entry(row)
                .Properties)
            .Select(property => property.CurrentValue));

        /// <summary>Counts the effects no recipient has confirmed.</summary>
        internal Task<int> CountWaitingAsync() => Db
            .Set<ScimDeliveryMessage>()
            .CountAsync(row => row.State != ScimDeliveryState.Confirmed, TestCancellationToken);

        internal async Task<ScimProfileFieldEffect> InspectNameAsync() => await Admin.InspectProfileAsync(
                Hr,
                "app",
                Identity(Alice),
                nameof(AppAccount.Name),
                TestCancellationToken)
            ?? throw new InvalidOperationException("The account has no managed name.");

        internal async Task<long> TargetRevisionAsync(
            string account
        ) => await Db
            .Set<ScimAccountRecord>()
            .AsNoTracking()
            .Where(row => row.Account == account)
            .Select(row => row.Revision)
            .SingleAsync(TestCancellationToken);

        internal async Task<bool?> DesiredAsync(
            string account = Alice
        ) => await Db
            .Set<ScimAccountRecord>()
            .AsNoTracking()
            .Where(row => row.Account == account)
            .Select(row => row.Desired)
            .SingleAsync(TestCancellationToken);

        /// <summary>Changes the local account the host reads, and its copy at the recipient.</summary>
        internal async Task ChangeLocallyAsync(
            Action<AppAccount> change,
            string account = Alice
        )
        {
            await using (var db = OpenStore())
            {
                change(
                    await db
                        .Accounts
                        .AsTracking()
                        .SingleAsync(row => row.Key == account, TestCancellationToken));

                await db.SaveChangesAsync(TestCancellationToken);
            }

            if (_recipient is not null)
            {
                await using var target = CreateDbContext();
                change(
                    await target
                        .Accounts
                        .AsTracking()
                        .SingleAsync(row => row.Key == account, TestCancellationToken));

                await target.SaveChangesAsync(TestCancellationToken);
            }
        }

        /// <summary>Delivers every waiting effect; the inline registrations have none.</summary>
        internal async Task SettleAsync()
        {
            if (Path != ScimAccountPath.Durable)
            {
                return;
            }

            var dispatcher = Dispatcher;
            while (await dispatcher.DispatchAsync(TestCancellationToken) == ScimDeliveryProgress.Confirmed) { }

            var waiting = await Db
                .Set<ScimDeliveryMessage>()
                .AsNoTracking()
                .Where(row => row.State != ScimDeliveryState.Confirmed && row.State != ScimDeliveryState.Superseded)
                .Select(row => $"{row.State} {row.OutcomeReason}")
                .ToListAsync(TestCancellationToken);

            if (waiting.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The arranged effects did not reach the recipient: {string.Join(", ", waiting)}.");
            }
        }

        /// <summary>Reads the account the application uses once every effect has arrived.</summary>
        internal async Task<AccountView> ReadAsync(
            string account = Alice
        )
        {
            await SettleAsync();

            return await ReadUnsettledAsync(account);
        }

        /// <summary>Reads the account the application uses while effects may still wait.</summary>
        internal async Task<AccountView> ReadUnsettledAsync(
            string account = Alice
        )
        {
            await using DbContext db = _recipient is null
                ? OpenStore()
                : CreateDbContext();

            return (await db
                .Set<AppAccount>()
                .AsNoTracking()
                .SingleAsync(row => row.Key == account, TestCancellationToken)).View();
        }
    }
}
