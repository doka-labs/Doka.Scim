namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimGroupMemberRecord
{
    internal string? DisplayMatch { get; set; }
    internal string? DisplaySort { get; set; }
    internal string? TypeMatch { get; set; }
    internal string? TypeSort { get; set; }
    internal string? ExactTypeMatch { get; set; }
    internal string? ExactTypeSort { get; set; }
    internal long ExactTypeBucket { get; set; }
    internal string? ReferenceFragment { get; set; }
    internal long DisplayBucket { get; set; }
    internal long TypeBucket { get; set; }

    internal void PrepareExactType(
        ScimTextOrder order
    )
    {
        ExactTypeMatch = ScimIdentitySearchKeys.Match(Type);
        ExactTypeSort = ScimIdentitySearchKeys.Sort(Type, true, order);
        ExactTypeBucket = ScimIdentitySearchKeys.Bucket(ExactTypeSort);
    }

    internal void PrepareSearch(
        ScimTextOrder order
    )
    {
        var display = Display is null
            ? null
            : ScimStringComparison.GetKey(Display, false);

        DisplayMatch = ScimIdentitySearchKeys.Match(display);
        DisplaySort = ScimIdentitySearchKeys.Sort(display);
        var type = Type is null
            ? null
            : ScimStringComparison.GetKey(Type, false);

        TypeMatch = ScimIdentitySearchKeys.Match(type);
        TypeSort = ScimIdentitySearchKeys.Sort(type);
        DisplayBucket = ScimIdentitySearchKeys.Bucket(DisplaySort);
        TypeBucket = ScimIdentitySearchKeys.Bucket(TypeSort);
        PrepareExactType(order);
        ReferenceFragment = ScimIdentitySearchKeys.Match(Reference);
    }
}
