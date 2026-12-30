using System.Security.Cryptography;
using System.Text;
using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Domain.Inventory;

/// <summary>
/// Relevé d'inventaire daté. Les éléments sont triés de façon stable ; l'empreinte permet de ne transmettre
/// un nouvel inventaire qu'en cas de changement réel (la date du relevé n'entre pas dans l'empreinte).
/// </summary>
public sealed class InventorySnapshot
{
    /// <summary>Nombre maximal d'éléments par relevé (contrat d'échange).</summary>
    public const int MaxItems = 2000;

    /// <summary>Crée un relevé d'inventaire.</summary>
    /// <param name="observedAt">Date du relevé en UTC.</param>
    /// <param name="coverage">Couverture du relevé.</param>
    /// <param name="hostName">Nom du poste, s'il a pu être lu.</param>
    /// <param name="items">Au plus <see cref="MaxItems"/> éléments.</param>
    public InventorySnapshot(DateTimeOffset observedAt, InventoryCoverage coverage, string? hostName, IEnumerable<InventoryItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (!Enum.IsDefined(coverage))
        {
            throw new ArgumentOutOfRangeException(nameof(coverage), coverage, "Couverture inconnue.");
        }

        var ordered = items.OrderBy(item => item.SortKey, StringComparer.Ordinal).ToArray();
        if (ordered.Length > MaxItems || ordered.Any(item => item is null))
        {
            throw new ArgumentException($"Un relevé contient au plus {MaxItems} éléments non nuls.", nameof(items));
        }

        ObservedAt = Observation.EnsureUtc(observedAt, nameof(observedAt));
        Coverage = coverage;
        HostName = InventoryValue.Clean(hostName, 63);
        Items = ordered;
        Fingerprint = ComputeFingerprint(Coverage, HostName, ordered);
    }

    /// <summary>Date du relevé.</summary>
    public DateTimeOffset ObservedAt { get; }

    /// <summary>Couverture du relevé.</summary>
    public InventoryCoverage Coverage { get; }

    /// <summary>Nom du poste.</summary>
    public string? HostName { get; }

    /// <summary>Éléments triés de façon stable.</summary>
    public IReadOnlyList<InventoryItem> Items { get; }

    /// <summary>Empreinte SHA-256 du contenu (hors date du relevé).</summary>
    public string Fingerprint { get; }

    private static string ComputeFingerprint(InventoryCoverage coverage, string? hostName, IEnumerable<InventoryItem> items)
    {
        var builder = new StringBuilder();
        builder.Append(coverage).Append('\n').Append(hostName).Append('\n');
        foreach (var item in items)
        {
            builder.Append(item.SortKey)
                .Append('\u001f').Append(item.CapacityBytes)
                .Append('\u001f').Append(string.Join(',', item.Addresses))
                .Append('\u001f').Append(item.Health)
                .Append('\u001f').Append(string.Join(';', item.Attributes.Select(pair => pair.Key + "=" + pair.Value)))
                .Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
