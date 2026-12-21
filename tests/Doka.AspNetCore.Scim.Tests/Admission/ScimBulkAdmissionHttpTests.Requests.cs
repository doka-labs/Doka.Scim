using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimBulkAdmissionHttpTests
{
    private static ScimProviderTestPolicy Policy(
        ScimAdmissionProbe probe,
        bool reserve
    ) => new()
    {
        BulkOptions = new ScimBulkOptions { ReserveSerialRequest = reserve },
        ConfigureServices = services => services.AddSingleton<IScimAdmissionCoordinator>(probe),
    };

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => Assert.IsType<string>(
        (await host.CreateUserAsync("existing", cancellationToken))
        .GetProperty("id")
        .GetString(),
        exactMatch: false);

    /// <summary>Holds a Bulk request inside its PATCH operation, after its first operation was applied.</summary>
    private static (Task Working, TaskCompletionSource Proceed) PauseTheFirstPatch(
        ScimProviderTestPolicy policy
    )
    {
        var working = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var authorizations = 0;
        policy.BeforeResolve = async (operation, cancellationToken) =>
        {
            if (operation == ScimProvisioningOperation.Patch
                && Interlocked.Increment(ref authorizations) == 1)
            {
                working.SetResult();
                await proceed.Task.WaitAsync(cancellationToken);
            }
        };

        return (working.Task, proceed);
    }

    private static Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string request,
        string id,
        CancellationToken cancellationToken
    ) => request switch
    {
        "POST /Bulk" => host.SendAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            $$$"""{"schemas":["{{{BulkSchema}}}"],"Operations":[{{{Create("second", "second")}}}]}"""),
        "POST /Users" => host.SendAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"second"}"""),
        _ => host.SendAsync(HttpMethod.Get, "/Users/" + id, cancellationToken),
    };

    private static string Bulk(
        string id
    ) => $$$"""
        {"schemas":["{{{BulkSchema}}}"],"Operations":[{{{Create("one", "created")}}},{{{Rename(id, "changed")}}},
        {{{Create("two", "later")}}}]}
        """;

    private static string Create(
        string bulkId,
        string userName
    ) => $$$"""
        {"method":"POST","path":"/Users","bulkId":"{{{bulkId}}}","data":{"schemas":["{{{UserSchema}}}"],
        "userName":"{{{userName}}}"}}
        """;

    private static string Rename(
        string id,
        string userName
    ) => $$$"""
        {"method":"PATCH","path":"/Users/{{{id}}}","data":{"schemas":["{{{PatchSchema}}}"],
        "Operations":[{"op":"replace","path":"userName","value":"{{{userName}}}"}]}}
        """;

    private static string?[] Statuses(
        JsonElement reply
    ) => reply
        .GetProperty("Operations")
        .EnumerateArray()
        .Select(operation => operation
            .GetProperty("status")
            .GetString())

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string Version(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("meta")
            .GetProperty("version")
            .GetString(),
        exactMatch: false);

    private static void AssertOccupied(
        string text
    )
    {
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            Occupied,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    /// <summary>
    /// Holds the permit a test takes from inside the entry callback, and the flag that arms the next entry.
    /// </summary>
    private sealed class Occupation
    {
        private int _armed;
        private IScimAdmissionLease? _lease;

        internal void Arm(
            bool armed
        ) => Volatile.Write(
            ref _armed,
            armed
                ? 1
                : 0);

        internal bool Disarm() => Interlocked.Exchange(ref _armed, 0) == 1;

        internal void Hold(
            IScimAdmissionLease? lease
        ) => Volatile.Write(ref _lease, lease);

        internal void Release() => Assert
            .IsType<IScimAdmissionLease>(Volatile.Read(ref _lease), exactMatch: false)
            .Dispose();
    }
}
