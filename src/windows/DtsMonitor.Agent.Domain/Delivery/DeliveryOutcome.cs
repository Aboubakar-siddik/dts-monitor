namespace DtsMonitor.Agent.Domain.Delivery;

/// <summary>Nature du résultat obtenu pour un lot lors d'une tentative d'envoi.</summary>
public enum DeliveryOutcomeKind
{
    /// <summary>Le serveur a enregistré durablement le lot.</summary>
    Accepted,

    /// <summary>Le serveur avait déjà enregistré ce lot à l'identique.</summary>
    Duplicate,

    /// <summary>Le serveur demande de renvoyer le même lot plus tard.</summary>
    Retry,

    /// <summary>Le serveur refuse définitivement le lot.</summary>
    Rejected,

    /// <summary>Même identifiant, contenu différent : rapprochement nécessaire.</summary>
    Conflict,

    /// <summary>Aucun résultat reçu pour ce lot (coupure, délai dépassé, résultat absent).</summary>
    NoResult,
}

/// <summary>Résultat d'une tentative d'envoi pour un lot.</summary>
public sealed record DeliveryOutcome
{
    /// <summary>Longueur maximale d'un code de résultat (contrat d'échange).</summary>
    public const int MaxCodeLength = 60;

    private DeliveryOutcome(DeliveryOutcomeKind kind, string? code, TimeSpan? retryAfter)
    {
        Kind = kind;
        Code = code;
        RetryAfter = retryAfter;
    }

    /// <summary>Nature du résultat.</summary>
    public DeliveryOutcomeKind Kind { get; }

    /// <summary>Code explicatif fourni par le serveur, le cas échéant.</summary>
    public string? Code { get; }

    /// <summary>Délai minimal avant nouvel envoi demandé par le serveur.</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>Lot enregistré durablement.</summary>
    /// <returns>Résultat correspondant.</returns>
    public static DeliveryOutcome Accepted() => new(DeliveryOutcomeKind.Accepted, null, null);

    /// <summary>Lot déjà enregistré à l'identique.</summary>
    /// <returns>Résultat correspondant.</returns>
    public static DeliveryOutcome Duplicate() => new(DeliveryOutcomeKind.Duplicate, null, null);

    /// <summary>Aucun résultat reçu pour ce lot.</summary>
    /// <returns>Résultat correspondant.</returns>
    public static DeliveryOutcome NoResult() => new(DeliveryOutcomeKind.NoResult, null, null);

    /// <summary>Le serveur demande un nouvel envoi ultérieur.</summary>
    /// <param name="code">Code explicatif.</param>
    /// <param name="retryAfter">Délai minimal demandé, entre 1 seconde et 24 heures.</param>
    /// <returns>Résultat correspondant.</returns>
    public static DeliveryOutcome Retry(string code, TimeSpan? retryAfter = null)
    {
        if (retryAfter is { } delay && (delay < TimeSpan.FromSeconds(1) || delay > TimeSpan.FromDays(1)))
        {
            throw new ArgumentOutOfRangeException(nameof(retryAfter), delay, "Le délai demandé doit être compris entre 1 seconde et 24 heures.");
        }

        return new(DeliveryOutcomeKind.Retry, ValidateCode(code), retryAfter);
    }

    /// <summary>Refus définitif du lot.</summary>
    /// <param name="code">Code explicatif.</param>
    /// <returns>Résultat correspondant.</returns>
    public static DeliveryOutcome Rejected(string code) => new(DeliveryOutcomeKind.Rejected, ValidateCode(code), null);

    /// <summary>Conflit de contenu pour un identifiant déjà connu.</summary>
    /// <param name="code">Code explicatif.</param>
    /// <returns>Résultat correspondant.</returns>
    public static DeliveryOutcome Conflict(string code) => new(DeliveryOutcomeKind.Conflict, ValidateCode(code), null);

    private static string ValidateCode(string code)
    {
        var trimmed = code?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxCodeLength)
        {
            throw new ArgumentException($"Le code est obligatoire et limité à {MaxCodeLength} caractères.", nameof(code));
        }

        return trimmed;
    }
}
