using System.Collections.ObjectModel;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     The key ring of a host whose processes restart. Every change opens a new provider on the stored keys, as a
///     restarted process does, because a running provider keeps its keys in memory.
/// </summary>
internal sealed class ScimFdoLabKeyRing : IDataProtectionProvider
{
    private readonly Repository _repository = new();
    private IDataProtectionProvider _provider;

    internal ScimFdoLabKeyRing()
    {
        _provider = Open()
            .GetRequiredService<IDataProtectionProvider>();
    }

    public IDataProtector CreateProtector(
        string purpose
    ) => _provider.CreateProtector(purpose);

    /// <summary>Makes a new key the current one; the earlier keys stay available for reading.</summary>
    internal void Rotate()
    {
        var now = DateTimeOffset.UtcNow;
        Manager()
            .CreateNewKey(now, now.AddDays(90));

        Restart();
    }

    internal void Revoke()
    {
        Manager()
            .RevokeAllKeys(DateTimeOffset.UtcNow, "The case revokes every key.");

        Restart();
    }

    /// <summary>Loses every stored key and returns them as a backup.</summary>
    internal IReadOnlyCollection<XElement> Lose()
    {
        var backup = _repository.GetAllElements();
        _repository.Replace([]);
        Restart();

        return backup;
    }

    internal void Restore(
        IReadOnlyCollection<XElement> backup
    )
    {
        _repository.Replace(backup);
        Restart();
    }

    private void Restart() => _provider = Open()
        .GetRequiredService<IDataProtectionProvider>();

    private IKeyManager Manager() => Open()
        .GetRequiredService<IKeyManager>();

    private ServiceProvider Open()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.Configure<KeyManagementOptions>(options => options.XmlRepository = _repository);

        return services.BuildServiceProvider();
    }

    private sealed class Repository : IXmlRepository
    {
        private readonly List<XElement> _elements = [];

        public IReadOnlyCollection<XElement> GetAllElements() => new ReadOnlyCollection<XElement>(_elements.ToList());

        public void StoreElement(
            XElement element,
            string friendlyName
        ) => _elements.Add(element);

        internal void Replace(
            IReadOnlyCollection<XElement> elements
        )
        {
            _elements.Clear();
            _elements.AddRange(elements);
        }
    }
}
