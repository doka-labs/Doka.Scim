namespace Doka.Scim.Protocol.Discovery;

internal static partial class ScimHelpPage
{
    private static readonly string[] s_writeMethods =
    [
        ScimHttpMethods.Post, ScimHttpMethods.Put, ScimHttpMethods.Patch, ScimHttpMethods.Delete,
    ];

    // WHY: Every statement is read from the code that acts on it: the error document from the writer of the HTTP
    // channel, the outcomes from the checks that reject a request, and the settings from the caller's channel.
    private static void Rules(
        StringBuilder html,
        ScimChannel? channel
    )
    {
        html.Append("<h2>Rules of this service</h2>\n<ul>\n<li>Errors are JSON documents with the members ");
        var error = ScimErrorDocument.Create(
            ScimHttpStatusCodes.BadRequest,
            string.Empty,
            ScimErrorKeywords.InvalidSyntax);

        html.Append(string.Join(", ", error.Select(member => "<code>" + s_encoder.Encode(member.Key) + "</code>")));
        html.Append("; <code>");
        Encode(html, ScimAttributeNames.Schemas);
        html.Append("</code> holds <code>");
        Encode(html, ScimMessageUris.Error);
        html.Append("</code> and <code>");
        Encode(html, ScimMessageMembers.ScimType);
        html.Append("</code> is present only where a keyword applies.</li>\n");
        if (channel is not null)
        {
            ChannelRules(html, channel);
        }

        html.Append("</ul>\n");
    }

    private static void ChannelRules(
        StringBuilder html,
        ScimChannel channel
    )
    {
        html.Append("<li>Compatibility profile of your connection: <code>");
        Encode(html, channel.CompatibilityProfile.ToString());
        html.Append("</code>.</li>\n");
        if (channel.RejectUnknownMembers)
        {
            var rejection = ScimUnknownMemberNotice.Rejection([]);
            html.Append("<li>Your connection rejects a member that no schema of the resource type defines with ");
            html.Append("status ");
            html.Append(rejection.Status.ToString(CultureInfo.InvariantCulture));
            html.Append(" and <code>");
            Encode(html, rejection.ScimType ?? string.Empty);
            html.Append("</code>.</li>\n");
        }

        if (channel.RequireIfMatch)
        {
            var conditions = ScimHttpPreconditions.Parse(ScimConditionFields.None, TimeProvider.System);
            var required = s_writeMethods
                .Select(method => (Method: method,
                    Status: conditions.Evaluate(
                        method,
                        true,
                        null,
                        null,
                        ScimHttpPreconditions.RequiresIfMatch(true, method))))
                .Where(check => check.Status is not null)
                .ToArray();

            html.Append("<li>Your connection requires an <code>If-Match</code> header naming an entity tag on ");
            Encode(html, string.Join(", ", required.Select(check => check.Method)));
            html.Append(" of an existing resource; without one the answer is status ");
            html.Append(
                string.Join(
                    ", ",
                    required
                        .Select(check => check.Status)
                        .Distinct()));

            html.Append(".</li>\n");
        }
    }
}
