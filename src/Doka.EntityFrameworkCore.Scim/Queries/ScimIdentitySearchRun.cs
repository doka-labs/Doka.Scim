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
    private readonly List<string> _typedFields = [];
    private readonly List<string> _typedTypes = [];
    private readonly ScimTextOrder _textOrder;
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
            try
            {
                ConfigureSort(branch);
            }
            catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.Forbidden
                && branch.Variant is not null)
            {
                _excluded.Add(branch.Key);
            }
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

    private void ConfigureSort(
        ScimSearchBranch branch
    )
    {
        var item = branch.Request;
        if (TryConfigurePairingSort(branch))
        {
            return;
        }

        if (_multiple
            && !item.ResourceType.TryResolveAttribute(
                _sortPath.Schema,
                _sortPath.Attribute,
                _sortPath.SubAttribute,
                out _))
        {
            _absentSort.Add(branch.Key);
            return;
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
        if (TryConfigureBaseSort(branch, leaf))
        {
            return;
        }

        if (ScimMembershipReference.Applies(item, _sortPath))
        {
            _membershipSort.Add((branch, ScimMembershipSort.Resolve(item, _sortPath)));
            return;
        }

        if (ScimTypedSearchPredicate.IsStored(item, _sortPath))
        {
            ConfigureTypedSort(branch, leaf);
            return;
        }

        var field = ScimSearchFields.Resolve(item, _sortPath);
        if (_selectedField.HasValue
            && _selectedField != field)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidFilter,
                "The sort field has incompatible comparison semantics.");
        }

        _selectedField = field;
    }

    private bool TryConfigurePairingSort(
        ScimSearchBranch branch
    )
    {
        var item = branch.Request;
        if (!ScimDeviceSchemas.TryGetPairingSchema(item.ResourceType, _sortPath.Schema, out var ble, out var pairing)
            || !pairing.TryGetAttribute(_sortPath.Attribute, out var member)
            || _sortPath.SubAttribute is not null)
        {
            return false;
        }

        if (ScimDeviceSchemas.IsExplicitNullMarker(pairing, member))
        {
            ScimPairingQuery.RequireFieldAccess(item, ble.Id, pairing.Id, member.Name);
            _sortType = member.Type;
            _absentSort.Add(branch.Key);

            return true;
        }

        ScimPairingQuery.Authorize(item, _devices, ble.Id, pairing.Id, member.Name);
        if (item is { Count: 0, After: null })
        {
            // WHY: A count without a continuation has no ordered rows or boundary to compare.
            _sortType = member.Type;

            return true;
        }

        throw ScimPairingQuery.Unsupported();
    }

    /// <summary>Configures sorts on metadata, the schema list and the resource type name of the base schema.</summary>
    private bool TryConfigureBaseSort(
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
            _metadata.Add(branch.Key, ScimSearchMetadata.Prefix(item, _version));
            return true;
        }

        if (!baseSchema
            || (!schemas && !typeName))
        {
            return false;
        }

        if (typeName
            && (!item.CanReadField(resourceType.BaseSchema.Id, ScimAttributeNames.Meta)
                || !item.CanReadField(resourceType.BaseSchema.Id, ScimAttributePaths.MetaResourceType)))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The sort is outside the authorized field scope.");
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

    private void ConfigureTypedSort(
        ScimSearchBranch branch,
        ScimAttributeDefinition leaf
    )
    {
        var item = branch.Request;
        var key = ScimTypedSort.Resolve(item, _sortPath, out var parent);
        if (_sortPath.SubAttribute is not null
            && ScimManagerDisplayQuery.Applies(parent.Schema, parent.Path + "." + leaf.Name))
        {
            _managerSort.Add(branch);
            return;
        }

        var parents = _sortPath.SubAttribute is null
            ? null
            : new ScimAttributeOccurrences(item, _context, _collation).RestrictedSortParents(parent);

        if (parents is not null)
        {
            _restrictedSorts.Add((branch.Key, key, parents));
            _typedTypes.Add(branch.Key);

            return;
        }

        _typedFields.Add(key);
        _typedTypes.Add(branch.Key);
    }
}
