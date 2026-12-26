namespace Doka.Scim.Accounts;

[Index(nameof(ScimId), IsUnique = true)]
public sealed class ApplicationAccount
{
    [MaxLength(32)]
    public required string Id { get; init; }

    [MaxLength(32)]
    public required string Incarnation { get; init; }

    [MaxLength(64)]
    public required string ScimId { get; init; }

    public string? Name { get; set; }

    // WHY: The managed profile assigns the property through its expression, which the analysis cannot see.
    [UsedImplicitly(ImplicitUseKindFlags.Assign)]
    public string? Locale { get; set; }

    public bool ProfileLinked { get; set; }
    public bool NameOwnedLocally { get; set; }
    public bool AdministrativeActive { get; set; }
    public bool SecurityLocked { get; set; }
    public bool EffectiveActive { get; set; }
    public bool LocalReader { get; set; }
    public bool ScimReader { get; set; }
}
