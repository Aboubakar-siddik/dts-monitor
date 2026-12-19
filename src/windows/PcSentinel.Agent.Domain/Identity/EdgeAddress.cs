namespace PcSentinel.Agent.Domain.Identity;

/// <summary>Adresse du serveur local : HTTPS obligatoire, sans identifiants, requête ni fragment (par exemple https://192.168.1.10:8443/).</summary>
public sealed record EdgeAddress
{
    private EdgeAddress(Uri value)
    {
        Value = value;
    }

    /// <summary>Adresse normalisée, terminée par « / ».</summary>
    public Uri Value { get; }

    /// <summary>Lit une adresse saisie. Un nom ou une adresse sans schéma reçoit « https:// ».</summary>
    /// <param name="text">Texte saisi.</param>
    /// <param name="address">Adresse normalisée.</param>
    /// <param name="error">Motif du refus.</param>
    /// <returns><see langword="true"/> si l'adresse est acceptable.</returns>
    public static bool TryParse(string? text, out EdgeAddress? address, out string? error)
    {
        address = null;
        error = null;
        var candidate = text?.Trim();
        if (string.IsNullOrEmpty(candidate))
        {
            error = "Adresse vide.";
            return false;
        }

        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
        {
            error = "Adresse illisible.";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "Seul HTTPS est accepté.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "L'adresse ne doit contenir ni identifiants, ni paramètres, ni fragment.";
            return false;
        }

        if (uri.AbsoluteUri.Length > 2048)
        {
            error = "Adresse trop longue.";
            return false;
        }

        var path = uri.AbsolutePath.EndsWith('/') ? uri.AbsolutePath : uri.AbsolutePath + "/";
        address = new EdgeAddress(new UriBuilder(uri) { Path = path }.Uri);
        return true;
    }

    /// <summary>Lit une adresse.</summary>
    /// <param name="text">Texte saisi.</param>
    /// <returns>Adresse normalisée.</returns>
    /// <exception cref="FormatException">Adresse non conforme.</exception>
    public static EdgeAddress Parse(string text) =>
        TryParse(text, out var address, out var error) ? address! : throw new FormatException(error);

    /// <inheritdoc />
    public override string ToString() => Value.AbsoluteUri;
}
