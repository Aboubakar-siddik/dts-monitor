namespace DtsMonitor.Agent.Domain.Identity;

/// <summary>
/// Empreinte SHA-256 de l'ancre de confiance du serveur local (autorité locale ou certificat du serveur), transmise
/// hors bande avec le code d'invitation (A3). Normalisée en 64 caractères hexadécimaux majuscules.
/// </summary>
public readonly record struct TrustFingerprint
{
    private TrustFingerprint(string value)
    {
        Value = value;
    }

    /// <summary>Empreinte normalisée.</summary>
    public string Value { get; }

    /// <summary>Lit une empreinte saisie ou collée ; séparateurs « : », « - » et espaces admis, casse indifférente.</summary>
    /// <param name="text">Texte saisi.</param>
    /// <param name="fingerprint">Empreinte normalisée.</param>
    /// <returns><see langword="true"/> si le texte représente exactement 32 octets.</returns>
    public static bool TryParse(string? text, out TrustFingerprint fingerprint)
    {
        fingerprint = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var hex = new string(text.Where(character => character is not (':' or '-' or ' ')).ToArray()).ToUpperInvariant();
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit))
        {
            return false;
        }

        fingerprint = new TrustFingerprint(hex);
        return true;
    }

    /// <summary>Lit une empreinte.</summary>
    /// <param name="text">Texte saisi.</param>
    /// <returns>Empreinte normalisée.</returns>
    /// <exception cref="FormatException">Texte non conforme.</exception>
    public static TrustFingerprint Parse(string text) =>
        TryParse(text, out var fingerprint)
            ? fingerprint
            : throw new FormatException("L'empreinte doit comporter 64 caractères hexadécimaux (SHA-256).");

    /// <inheritdoc />
    public override string ToString() => Value ?? string.Empty;
}
