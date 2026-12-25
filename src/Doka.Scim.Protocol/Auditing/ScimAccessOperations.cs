namespace Doka.Scim.Protocol.Auditing;

/// <summary>The operation categories of an access observation.</summary>
internal static class ScimAccessOperations
{
    internal const string Bulk = "Bulk";
    internal const string Collect = "Collect";
    internal const string Push = "Push";
    internal const string Search = "Search";

    /// <summary>Names the category of a method.</summary>
    internal static string Of(
        string method
    ) => method switch
    {
        ScimHttpMethods.Get => "Get", ScimHttpMethods.Post => "Post", ScimHttpMethods.Put => "Put",
        ScimHttpMethods.Patch => "Patch", ScimHttpMethods.Delete => "Delete",
        ScimHttpMethods.Head => "Head", ScimHttpMethods.Options => "Options", _ => "Other",
    };
}
