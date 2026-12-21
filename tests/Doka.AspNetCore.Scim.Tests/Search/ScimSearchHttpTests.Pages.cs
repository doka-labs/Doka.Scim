using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Reads and inspects search pages for the cases of the search tests.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    /// <summary>Reads a successful search page.</summary>
    private async Task<JsonObject> PageAsync(
        string path,
        string principal,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(path, principal, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await BodyAsync(response, cancellationToken);
    }

    /// <summary>Reads the status and the body of a response that may be an error.</summary>
    private async Task<SearchReply> ReplyAsync(
        string path,
        string principal,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(path, principal, cancellationToken);
        return new SearchReply(response.StatusCode, await BodyAsync(response, cancellationToken));
    }

    /// <summary>Gets the user names of the page in wire order.</summary>
    private static string?[] UserNames(
        JsonObject page
    ) => (page["Resources"]
                ?.AsArray()
            ?? [])
        .Select(item => (string?)item?["userName"])

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    /// <summary>Gets the user name of the first resource of the page.</summary>
    private static string? FirstUserName(
        JsonObject page
    ) => UserNames(page)
        .FirstOrDefault();

    /// <summary>Gets a cursor of the page that the next step of a case continues from.</summary>
    private static string CursorOf(
        JsonObject page,
        string link
    ) => (string?)page[link] ?? throw new InvalidOperationException("The page has no " + link + ".");

    /// <summary>The status and the body of one response.</summary>
    private sealed record SearchReply(
        HttpStatusCode Status,
        JsonObject Body
    )
    {
        internal string? ScimType => (string?)Body["scimType"];
    }
}
