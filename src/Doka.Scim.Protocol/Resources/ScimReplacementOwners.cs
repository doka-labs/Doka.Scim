namespace Doka.Scim.Protocol.Resources;

internal static partial class ScimReplacementOwners
{
    internal static int?[] Resolve(
        ScimAttributeDefinition list,
        JsonElement before,
        JsonElement after,
        ScimFilterEvaluator evaluator,
        bool unmatchedOnAmbiguity = false,
        ISet<int>? ambiguousPrevious = null,
        bool inputOmitsReadOnly = false
    )
    {
        var old = before
            .EnumerateArray()
            .ToArray();

        var next = after
            .EnumerateArray()
            .ToArray();

        var owners = new int?[next.Length];
        if (old.Length == 0
            || next.Length == 0)
        {
            return owners;
        }

        if (JsonElement.DeepEquals(before, after))
        {
            for (var index = 0; index < owners.Length; index++)
            {
                owners[index] = index;
            }

            return owners;
        }

        new Matching(
            list,
            old,
            next,
            owners,
            evaluator,
            unmatchedOnAmbiguity,
            ambiguousPrevious,
            inputOmitsReadOnly).MatchAll();

        return owners;
    }

    private static void Rank(
        Dictionary<int, (int Score, int Index, bool Tied)> candidates,
        int key,
        int index,
        int score
    )
    {
        if (!candidates.TryGetValue(key, out var current)
            || score > current.Score)
        {
            candidates[key] = (score, index, false);
        }
        else if (score == current.Score)
        {
            candidates[key] = (score, current.Index, true);
        }
    }

    private static JsonElement Member(
        JsonElement item,
        string name
    ) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value)
        ? value
        : default;

    private static string? TextKey(
        ScimAttributeDefinition? field,
        JsonElement item
    ) => field?.Type == ScimAttributeType.Text && Member(item, field.Name) is { ValueKind: JsonValueKind.String } text
        ? ScimStringComparison.GetKey(text.GetRequiredString(), field.CaseExact == true)
        : null;

    private static ScimProtocolException Ambiguous() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.Mutability,
        "The replacement cannot determine which element owns the protected attributes.");
}
