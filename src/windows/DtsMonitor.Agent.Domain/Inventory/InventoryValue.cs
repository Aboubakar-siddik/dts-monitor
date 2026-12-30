using System.Globalization;

namespace DtsMonitor.Agent.Domain.Inventory;

/// <summary>
/// Normalisation des valeurs textuelles d'inventaire : espaces superflus retirés, valeurs génériques
/// des fabricants (« To be filled by O.E.M. », « Default string »…) considérées comme absentes.
/// Aucune valeur n'est inventée : une donnée douteuse devient une donnée absente.
/// </summary>
public static class InventoryValue
{
    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "To be filled by O.E.M.",
        "To Be Filled By O.E.M.",
        "Default string",
        "System Serial Number",
        "System Product Name",
        "System manufacturer",
        "Not Specified",
        "Not Applicable",
        "None",
        "N/A",
        "NA",
        "Unknown",
        "Base Board Serial Number",
        "Chassis Serial Number",
        "OEM",
        "Invalid",
        "0",
    };

    /// <summary>Retourne la valeur nettoyée et limitée en longueur, ou <see langword="null"/> si elle est absente ou générique.</summary>
    /// <param name="value">Valeur brute.</param>
    /// <param name="maxLength">Longueur maximale autorisée.</param>
    /// <returns>Valeur exploitable ou <see langword="null"/>.</returns>
    public static string? Clean(string? value, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var collapsed = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim('\0', ' ');
        if (collapsed.Length == 0 || Placeholders.Contains(collapsed) || IsRepeatedCharacter(collapsed))
        {
            return null;
        }

        return collapsed.Length <= maxLength ? collapsed : collapsed[..maxLength].TrimEnd();
    }

    /// <summary>Convertit un entier en texte invariant.</summary>
    /// <param name="value">Valeur entière.</param>
    /// <returns>Texte invariant.</returns>
    public static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool IsRepeatedCharacter(string value) =>
        value.Length >= 4 && value.All(character => character == value[0] && (character is '0' or 'F' or 'f' or 'X' or 'x' or '-' or '.'));
}
