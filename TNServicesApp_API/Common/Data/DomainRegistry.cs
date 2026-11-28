using System.Collections.Frozen;
using TNServicesApp_API.Common.Configuration;

namespace TNServicesApp_API.Common.Data;

public sealed record PublicDomain(string Code, string Name, bool IsEnabled);

/// <summary>
/// Which domains exist and which database each one uses (from "Domains" in appsettings).
/// There is NO common database: login, sessions and everything else of a domain
/// live in that domain's own database. Built once at start-up; lookups are O(1).
/// </summary>
public interface IDomainRegistry
{
    IReadOnlyList<PublicDomain> Public { get; }
    IReadOnlyCollection<string> EnabledCodes { get; }
    bool IsEnabled(string? code);
    /// <summary>Connection string of an ENABLED domain; throws for anything else (programming error).</summary>
    string ConnectionString(string code);
}

public sealed class DomainRegistry : IDomainRegistry
{
    private readonly FrozenDictionary<string, string> _connections;

    public IReadOnlyList<PublicDomain> Public { get; }
    public IReadOnlyCollection<string> EnabledCodes => _connections.Keys;

    public DomainRegistry(IConfiguration config)
    {
        var defs = config.GetSection(DomainDefinition.Section).Get<List<DomainDefinition>>() ?? [];
        var connections = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var d in defs)
        {
            if (string.IsNullOrWhiteSpace(d.Code) || d.Code.Any(c => c is < 'a' or > 'z'))
                throw new InvalidOperationException($"Domains: invalid code '{d.Code}'.");
            if (!d.Enabled) continue;

            var cs = config.GetConnectionString(d.ConnectionStringName);
            if (string.IsNullOrWhiteSpace(cs))
                throw new InvalidOperationException($"Domain '{d.Code}' is enabled but ConnectionStrings:{d.ConnectionStringName} is not configured.");
            if (!connections.TryAdd(d.Code, cs))
                throw new InvalidOperationException($"Domains: duplicate code '{d.Code}'.");
        }

        if (connections.Count == 0)
            throw new InvalidOperationException("Domains: at least one domain must be enabled.");

        _connections = connections.ToFrozenDictionary(StringComparer.Ordinal);
        Public = defs.OrderBy(d => d.SortOrder).Select(d => new PublicDomain(d.Code, d.Name, d.Enabled)).ToArray();
    }

    public bool IsEnabled(string? code) => code is not null && _connections.ContainsKey(code);

    public string ConnectionString(string code) =>
        _connections.TryGetValue(code, out var cs) ? cs : throw new InvalidOperationException($"Domain '{code}' is not enabled.");
}
