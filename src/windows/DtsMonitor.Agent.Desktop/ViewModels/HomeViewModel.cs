using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.ViewModels;

/// <summary>Travail affiché sur l'accueil.</summary>
internal sealed record JobItem(string Name, string Status, string? Detail, Severity Severity);

/// <summary>Accueil : état du service, du lien avec le serveur et de la transmission.</summary>
internal sealed partial class HomeViewModel : ObservableObject
{
    public HomeViewModel()
    {
        Headline = "Connexion au service…";
        HeadlineDetail = string.Empty;
    }

    [ObservableProperty]
    public partial string Headline { get; set; }

    [ObservableProperty]
    public partial string HeadlineDetail { get; set; }

    [ObservableProperty]
    public partial Severity Severity { get; set; }

    [ObservableProperty]
    public partial bool IsEnrolled { get; set; }

    [ObservableProperty]
    public partial string? ServerAddress { get; set; }

    [ObservableProperty]
    public partial string? KeyProtection { get; set; }

    [ObservableProperty]
    public partial string? Certificate { get; set; }

    [ObservableProperty]
    public partial string? LastConfirmed { get; set; }

    [ObservableProperty]
    public partial string? Pending { get; set; }

    [ObservableProperty]
    public partial Severity PendingSeverity { get; set; }

    [ObservableProperty]
    public partial string? Policy { get; set; }

    [ObservableProperty]
    public partial string? PendingEnrollment { get; set; }

    public ObservableCollection<JobItem> Jobs { get; } = [];

    public void ShowUnavailable(string reason)
    {
        Headline = "Service DTS Monitor arrêté";
        HeadlineDetail = $"{reason} La collecte n'est pas assurée tant que le service ne fonctionne pas ; ce n'est pas une panne du réseau.";
        Severity = Severity.Error;
        IsEnrolled = false;
        ServerAddress = KeyProtection = Certificate = LastConfirmed = Pending = Policy = PendingEnrollment = null;
        Jobs.Clear();
    }

    public void Update(AgentStatusView status, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(status);
        var installation = status.Installation;
        IsEnrolled = installation is not null;
        (Headline, HeadlineDetail, Severity) = (status.StorageProblem, installation?.Status) switch
        {
            ({ } problem, _) => ("Stockage local indisponible", problem, Severity.Error),
            (_, null) => ("Poste non enrôlé", "Le service fonctionne mais ne collecte ni n'envoie rien tant que le poste n'est pas enrôlé auprès d'un serveur local.", Severity.Warning),
            (_, "Revoked") => ("Installation révoquée", "Le serveur a révoqué ce poste : collecte et envoi arrêtés, données conservées. Un nouvel enrôlement est nécessaire.", Severity.Error),
            _ => ("Poste supervisé", "Collecte active.", Severity.Good),
        };

        ServerAddress = installation?.ServerAddress;
        KeyProtection = installation?.KeyProtection switch
        {
            "Tpm" => "Clé protégée par la puce TPM",
            "Software" => "Clé logicielle non exportable (puce TPM indisponible)",
            _ => null,
        };
        Certificate = installation is null
            ? null
            : now >= installation.CertificateExpiresAt
                ? $"Certificat expiré depuis le {Labels.Date(installation.CertificateExpiresAt)}"
                : $"Certificat valide jusqu'au {Labels.Date(installation.CertificateExpiresAt)}";

        var outbox = status.Outbox;
        LastConfirmed = outbox is null
            ? null
            : outbox.LastConfirmedAt is { } confirmed ? $"Dernier envoi confirmé {Labels.Ago(confirmed, now)}" : "Aucun envoi confirmé pour l'instant";
        Pending = outbox is null
            ? null
            : outbox.Pending == 0 && outbox.Isolated == 0
                ? "Aucun lot en attente"
                : $"{Labels.Lots(outbox.Pending)} en attente{(outbox.MissingSince is { } since ? $" depuis {Labels.Ago(since, now)}" : string.Empty)}{(outbox.Isolated > 0 ? $" · {Labels.Lots(outbox.Isolated)} isolé(s)" : string.Empty)} · file remplie à {outbox.FillPercent.ToString("0.#", Labels.French)} %";
        PendingSeverity = outbox switch
        {
            null => Severity.Neutral,
            { Level: "Full" } or { Isolated: > 0 } => Severity.Error,
            { Level: "Warning" } => Severity.Warning,
            { Pending: > 0 } => Severity.Neutral,
            _ => Severity.Good,
        };

        Policy = status.Policy.Revision == 0
            ? null
            : $"Cadences : mesures {Labels.Duration(status.Policy.SampleSeconds)} · signe de vie {Labels.Duration(status.Policy.HeartbeatSeconds)} · inventaire {status.Policy.InventoryHours} h (politique {status.Policy.Revision})";
        PendingEnrollment = status.PendingEnrollment is { } pending
            ? $"Demande d'enrôlement auprès de {pending.ServerAddress} en attente de réponse depuis {Labels.Ago(pending.CreatedAt, now)} : elle sera reprise automatiquement."
            : null;

        Jobs.Clear();
        foreach (var job in status.Jobs)
        {
            var detail = job.Warnings.Count > 0 ? string.Join(" ; ", job.Warnings) : job.Detail;
            Jobs.Add(new JobItem(Labels.Job(job.Name), job.IsOverdue ? "Bloqué" : Labels.Outcome(job.Outcome), detail, Labels.OutcomeSeverity(job.Outcome, job.Warnings.Count > 0, job.IsOverdue)));
        }
    }
}
