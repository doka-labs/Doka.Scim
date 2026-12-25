namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
/// Owns the state of one authorized identity search: the sort configuration of every branch, the composed row
/// query and the page read inside the search transaction.
/// </summary>
internal sealed partial class ScimIdentitySearchRun
{
    private readonly List<string> _absentSort = [];
    private readonly List<ScimSearchBranch> _branches;
    private readonly Dictionary<string, ScimIdentitySearchRequest> _byBranch;
    private readonly string _collation;
    private readonly Dictionary<string, string> _constants = new(StringComparer.Ordinal);
    private readonly DbContext _context;
    private readonly ScimDeviceCredentialStore? _devices;
    private readonly HashSet<string> _excluded = new(StringComparer.Ordinal);
    private readonly List<ScimSearchBranch> _managerSort = [];
    private readonly List<(ScimSearchBranch Branch, string Child)> _membershipSort = [];
    private readonly Dictionary<string, string> _metadata = new(StringComparer.Ordinal);
    private readonly bool _multiple;
    private readonly IScimUserNamePreparation _names;
    private readonly string? _provider;
    private readonly ScimIdentitySearchRequest _request;
    private readonly IReadOnlyList<ScimIdentitySearchRequest> _requests;
    private readonly List<(string Branch, string Field, IQueryable<ScimAttributeRecord> Parents)> _restrictedSorts = [];
    private readonly ScimFilterPath _sortPath;
    private readonly ScimTextOrder _textOrder;
    private readonly List<string> _typedFields = [];
    private readonly List<string> _typedTypes = [];
    private readonly bool _version;
    private ScimSearchField? _selectedField;
    private ScimAttributeType? _sortType;

    public ScimIdentitySearchRun(
        DbContext context,
        IScimUserNamePreparation names,
        ScimDeviceCredentialStore? devices,
        IReadOnlyList<ScimIdentitySearchRequest> requests,
        List<ScimSearchBranch> branches,
        Dictionary<string, ScimIdentitySearchRequest> byBranch,
        bool multiple
    )
    {
        _context = context;
        _names = names;
        _devices = devices;
        _requests = requests;
        _request = requests[0];
        _branches = branches;
        _byBranch = byBranch;
        _multiple = multiple;
        _provider = context.Database.ProviderName;
        _collation = ScimSqlCollation.Ordinal(_provider);
        _textOrder = ScimTextOrderOptions.Of(context);
        _sortPath = ScimSearchFields.SortPath(_request.SortBy);
        _version = string.Equals(
            _sortPath.SubAttribute,
            ScimAttributeNames.Version,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves the sort of every branch; a variant branch whose sort is forbidden leaves the search instead of
    /// failing it.
    /// </summary>
    public void ConfigureSorts()
    {
        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _branches.Count; index++)
        {
            var branch = _branches[index];
            if (TryConfigureSort(branch))
            {
                continue;
            }

            if (branch.Variant is null)
            {
                throw SortDenied();
            }

            _excluded.Add(branch.Key);
        }

        if (_absentSort.Count == _branches.Count
            && _sortType is null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                "The sort path is undefined for the selected resource types.");
        }
    }

    private static ScimProtocolException SortDenied() => new(
        ScimHttpStatusCodes.Forbidden,
        null,
        "The sort is outside the authorized field scope.");

    /// <summary>Configures the sort of a branch and reports whether the branch may read the sort field.</summary>
    private bool TryConfigureSort(
        ScimSearchBranch branch
    )
    {
        var item = branch.Request;
        if (ConfigurePairingSort(branch) is { } pairing)
        {
            return pairing;
        }

        if (_multiple
            && !item.ResourceType.TryResolveAttribute(
                _sortPath.Schema,
                _sortPath.Attribute,
                _sortPath.SubAttribute,
                out _))
        {
            _absentSort.Add(branch.Key);
            return true;
        }

        if (!item.ResourceType.TryResolveAttribute(
                _sortPath.Schema,
                _sortPath.Attribute,
                _sortPath.SubAttribute,
                out var leaf)
            || (_sortType.HasValue && _sortType != leaf.Type))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                "The sort path has incompatible or undefined comparison semantics.");
        }

        _sortType = leaf.Type;
        if (ConfigureBaseSort(branch, leaf) is { } configured)
        {
            return configured;
        }

        if (ScimMembershipReference.Applies(item, _sortPath))
        {
            if (ScimMembershipSort.Resolve(item, _sortPath) is not { } child)
            {
                return false;
            }

            _membershipSort.Add((branch, child));

            return true;
        }

        if (ScimTypedSearchPredicate.IsStored(item, _sortPath))
        {
            return TryConfigureTypedSort(branch, leaf);
        }

        if (ScimSearchFields.Resolve(item, _sortPath) is not { } field)
        {
            return false;
        }

        if (_selectedField.HasValue
            && _selectedField != field)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                "The sort field has incompatible comparison semantics.");
        }

        _selectedField = field;

        return true;
    }

    /// <summary>
    ///     Configures a sort on a pairing attribute and reports whether the branch may use it. The result is null when
    ///     the path names no such attribute.
    /// </summary>
    private bool? ConfigurePairingSort(
        ScimSearchBranch branch
    )
    {
        var item = branch.Request;
        if (!ScimDeviceSchemas.TryGetPairingSchema(item.ResourceType, _sortPath.Schema, out var ble, out var pairing)
            || !pairing.TryGetAttribute(_sortPath.Attribute, out var member)
            || _sortPath.SubAttribute is not null)
        {
            return null;
        }

        if (ScimDeviceSchemas.IsExplicitNullMarker(pairing, member))
        {
            if (!ScimPairingQuery.CanReadField(item, ble.Id, pairing.Id, member.Name))
            {
                return false;
            }

            _sortType = member.Type;
            _absentSort.Add(branch.Key);

            return true;
        }

        if (!ScimPairingQuery.CanQuery(item, _devices, ble.Id, pairing.Id, member.Name))
        {
            return false;
        }

        if (item is { Count: 0, After: null })
        {
            // WHY: A count without a continuation has no ordered rows or boundary to compare.
            _sortType = member.Type;

            return true;
        }

        throw ScimPairingQuery.Unsupported();
    }

    /// <summary>
    ///     Configures a sort on metadata, the schema list or the resource type name of the base schema and reports
    ///     whether the branch may read it. The result is null when the path names none of them.
    /// </summary>
    private bool? ConfigureBaseSort(
        ScimSearchBranch branch,
        ScimAttributeDefinition leaf
    )
    {
        var item = branch.Request;
        var resourceType = item.ResourceType;
        var baseSchema = _sortPath.Schema is null
            || string.Equals(_sortPath.Schema, resourceType.BaseSchema.Id, StringComparison.OrdinalIgnoreCase);

        var schemas = string.Equals(_sortPath.Attribute, ScimAttributeNames.Schemas, StringComparison.OrdinalIgnoreCase)
            && _sortPath.SubAttribute is null;

        var typeName = string.Equals(_sortPath.Attribute, ScimAttributeNames.Meta, StringComparison.OrdinalIgnoreCase)
            && string.Equals(
                _sortPath.SubAttribute,
                ScimAttributeNames.ResourceType,
                StringComparison.OrdinalIgnoreCase);

        if (baseSchema
            && string.Equals(_sortPath.Attribute, ScimAttributeNames.Meta, StringComparison.OrdinalIgnoreCase)
            && (_version
                || string.Equals(
                    _sortPath.SubAttribute,
                    ScimAttributeNames.Location,
                    StringComparison.OrdinalIgnoreCase)))
        {
            if (ScimSearchMetadata.Prefix(item, _version) is not { } prefix)
            {
                return false;
            }

            _metadata.Add(branch.Key, prefix);

            return true;
        }

        if (!baseSchema
            || (!schemas && !typeName))
        {
            return null;
        }

        if (typeName
            && (!item.CanReadField(resourceType.BaseSchema.Id, ScimAttributeNames.Meta)
                || !item.CanReadField(resourceType.BaseSchema.Id, ScimAttributePaths.MetaResourceType)))
        {
            return false;
        }

        var text = schemas
            ? resourceType.BaseSchema.Id
            : resourceType.Name;

        _constants.Add(
            branch.Key,
            ScimIdentitySearchKeys.Sort(
                ScimStringComparison.GetKey(text, leaf.CaseExact == true),
                leaf.CaseExact == true,
                _textOrder));

        return true;
    }

    private bool TryConfigureTypedSort(
        ScimSearchBranch branch,
        ScimAttributeDefinition leaf
    )
    {
        var item = branch.Request;
        if (ScimTypedSort.Resolve(item, _sortPath) is not var (key, parent))
        {
            return false;
        }

        if (_sortPath.SubAttribute is not null
            && ScimManagerDisplayQuery.Applies(parent.Schema, parent.Path + "." + leaf.Name))
        {
            _managerSort.Add(branch);
            return true;
        }

        var parents = _sortPath.SubAttribute is null
            ? null
            : new ScimAttributeOccurrences(item, _context, _collation).RestrictedSortParents(parent);

        if (parents is not null)
        {
            _restrictedSorts.Add((branch.Key, key, parents));
            _typedTypes.Add(branch.Key);

            return true;
        }

        _typedFields.Add(key);
        _typedTypes.Add(branch.Key);

        return true;
    }
}
