using System.Text.RegularExpressions;

namespace DtsMonitor.Agent.Domain.Inventory;

/// <summary>
/// Élément d'inventaire normalisé. Les champs suivent les limites du contrat d'échange ; les attributs
/// complémentaires (nombre de cœurs, passerelles…) sont conservés par l'agent même si le contrat ne les
/// transmet pas encore.
/// </summary>
public sealed partial record InventoryItem
{
    /// <summary>Longueur maximale du libellé.</summary>
    public const int MaxLabelLength = 180;

    /// <summary>Longueur maximale des champs descriptifs (fabricant, version, numéro de série).</summary>
    public const int MaxFieldLength = 120;

    /// <summary>Nombre maximal d'adresses par interface.</summary>
    public const int MaxAddresses = 32;

    /// <summary>Longueur maximale d'une adresse.</summary>
    public const int MaxAddressLength = 64;

    /// <summary>Nombre maximal d'attributs complémentaires.</summary>
    public const int MaxAttributes = 20;

    private InventoryItem()
    {
    }

    /// <summary>Catégorie.</summary>
    public required InventoryItemKind Kind { get; init; }

    /// <summary>Libellé.</summary>
    public required string Label { get; init; }

    /// <summary>Fabricant ou éditeur.</summary>
    public string? Manufacturer { get; init; }

    /// <summary>Version (logiciel, micrologiciel, pilote).</summary>
    public string? Version { get; init; }

    /// <summary>Numéro de série, s'il est lisible et non générique.</summary>
    public string? Serial { get; init; }

    /// <summary>Capacité en octets.</summary>
    public long? CapacityBytes { get; init; }

    /// <summary>Adresse matérielle normalisée (XX-XX-XX-XX-XX-XX).</summary>
    public string? Mac { get; init; }

    /// <summary>Adresses IP.</summary>
    public IReadOnlyList<string> Addresses { get; init; } = [];

    /// <summary>État de santé déclaré par le système.</summary>
    public InventoryHealth? Health { get; init; }

    /// <summary>Attributs complémentaires, triés par clé.</summary>
    public IReadOnlyDictionary<string, string> Attributes { get; init; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Crée un élément à partir de valeurs brutes : nettoyage, valeurs génériques écartées, limites appliquées.
    /// Retourne <see langword="null"/> si le libellé est absent, car un élément sans libellé n'est pas exploitable.
    /// </summary>
    /// <param name="kind">Catégorie.</param>
    /// <param name="label">Libellé brut.</param>
    /// <param name="manufacturer">Fabricant brut.</param>
    /// <param name="version">Version brute.</param>
    /// <param name="serial">Numéro de série brut.</param>
    /// <param name="capacityBytes">Capacité ; ignorée si négative ou nulle.</param>
    /// <param name="mac">Adresse matérielle brute.</param>
    /// <param name="addresses">Adresses IP.</param>
    /// <param name="health">État de santé.</param>
    /// <param name="attributes">Attributs complémentaires.</param>
    /// <returns>Élément normalisé, ou <see langword="null"/>.</returns>
    public static InventoryItem? Create(
        InventoryItemKind kind,
        string? label,
        string? manufacturer = null,
        string? version = null,
        string? serial = null,
        long? capacityBytes = null,
        string? mac = null,
        IEnumerable<string>? addresses = null,
        InventoryHealth? health = null,
        IEnumerable<KeyValuePair<string, string?>>? attributes = null)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Catégorie inconnue.");
        }

        var cleanLabel = InventoryValue.Clean(label, MaxLabelLength);
        if (cleanLabel is null)
        {
            return null;
        }

        var cleanAddresses = (addresses ?? [])
            .Select(address => InventoryValue.Clean(address, MaxAddressLength))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxAddresses)
            .ToArray();

        var cleanAttributes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in attributes ?? [])
        {
            var cleanValue = InventoryValue.Clean(value, MaxFieldLength);
            if (cleanValue is not null && AttributeKeyPattern().IsMatch(key) && cleanAttributes.Count < MaxAttributes)
            {
                cleanAttributes[key] = cleanValue;
            }
        }

        return new InventoryItem
        {
            Kind = kind,
            Label = cleanLabel,
            Manufacturer = InventoryValue.Clean(manufacturer, MaxFieldLength),
            Version = InventoryValue.Clean(version, MaxFieldLength),
            Serial = InventoryValue.Clean(serial, MaxFieldLength),
            CapacityBytes = capacityBytes is > 0 ? capacityBytes : null,
            Mac = NormalizeMac(mac),
            Addresses = cleanAddresses,
            Health = health,
            Attributes = cleanAttributes,
        };
    }

    /// <summary>Clé de tri stable, indépendante de l'ordre de lecture.</summary>
    internal string SortKey =>
        string.Join('\u001f', (int)Kind, Label, Manufacturer ?? string.Empty, Version ?? string.Empty, Serial ?? string.Empty, Mac ?? string.Empty);

    private static string? NormalizeMac(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac))
        {
            return null;
        }

        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length != 12 || hex.All(character => character == '0'))
        {
            return null;
        }

        return string.Join('-', Enumerable.Range(0, 6).Select(index => hex.Substring(index * 2, 2)));
    }

    [GeneratedRegex("^[a-z][a-zA-Z]*\\.[a-z][a-zA-Z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex AttributeKeyPattern();
}
