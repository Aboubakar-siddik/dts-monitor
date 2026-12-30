using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.ViewModels;

/// <summary>Ligne libellé / valeur.</summary>
internal sealed record SettingLine(string Label, string Value);

/// <summary>
/// Écran Paramètres (P4, tâche 4.11 partie 2) : configuration en vigueur, en lecture seule. La politique de collecte
/// vient du serveur et ne se modifie pas sur le poste ; changer de serveur passe par l'écran Enrôlement.
/// </summary>
internal sealed partial class SettingsViewModel : ObservableObject
{
    /// <summary>Dossier de données de l'agent.</summary>
    public static readonly string DataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DtsMonitor", "Agent");

    /// <summary>L'utilisateur demande à changer de serveur ou à réenrôler le poste.</summary>
    public event EventHandler? ChangeServerRequested;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    public ObservableCollection<SettingLine> Connection { get; } = [];

    public ObservableCollection<SettingLine> Collection { get; } = [];

    public ObservableCollection<SettingLine> Service { get; } = [];

    public void ShowUnavailable(string reason)
    {
        Connection.Clear();
        Collection.Clear();
        Service.Clear();
        Message = reason;
    }

    public void Update(AgentStatusView status)
    {
        ArgumentNullException.ThrowIfNull(status);
        Message = string.Empty;
        Connection.Clear();
        if (status.Installation is { } installation)
        {
            Connection.Add(new("Serveur local", installation.ServerAddress));
            Connection.Add(new("État de l'installation", installation.Status == "Revoked" ? "Révoquée par le serveur : réenrôlement nécessaire" : "Active"));
            Connection.Add(new("Identifiant du poste", installation.Id.ToString("D")));
            Connection.Add(new("Clé de l'agent", installation.KeyProtection == "Tpm" ? "Protégée par la puce TPM, non exportable" : "Logicielle, non exportable"));
            Connection.Add(new("Certificat valide jusqu'au", Labels.Date(installation.CertificateExpiresAt) + " (renouvelé automatiquement 45 jours avant)"));
        }
        else
        {
            Connection.Add(new("Serveur local", status.PendingEnrollment is { } pending ? $"Demande en attente auprès de {pending.ServerAddress}" : "Aucun : poste non enrôlé"));
        }

        var policy = status.Policy;
        Collection.Clear();
        Collection.Add(new("Origine", policy.Revision == 0 ? "Politique locale par défaut (en attente d'une politique du serveur)" : $"Politique du serveur, révision {policy.Revision}"));
        Collection.Add(new("Signe de vie", "toutes les " + Labels.Duration(policy.HeartbeatSeconds)));
        Collection.Add(new("Mesures", "toutes les " + Labels.Duration(policy.SampleSeconds)));
        Collection.Add(new("Inventaire", $"au moins toutes les {policy.InventoryHours} h, et à chaque changement"));

        Service.Clear();
        Service.Add(new("Version du service", status.ServiceVersion));
        Service.Add(new("Démarré le", Labels.DateTime(status.StartedAt)));
        Service.Add(new("Compte du service", @"NT SERVICE\DtsMonitorAgent"));
        Service.Add(new("Dossier de données", DataDirectory + " (réservé au service et aux administrateurs)"));
    }

    [RelayCommand]
    private void ChangeServer() => ChangeServerRequested?.Invoke(this, EventArgs.Empty);
}
