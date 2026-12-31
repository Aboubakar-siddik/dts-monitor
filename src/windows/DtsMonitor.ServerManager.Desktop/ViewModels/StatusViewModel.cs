using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Écran « État » : service Windows, adresses et empreinte à communiquer, base, postes.</summary>
internal sealed partial class StatusViewModel(IServiceControl service, IEdgeAdminClient admin, IClipboard clipboard, Func<bool> isConfigured) : ObservableObject
{
    [ObservableProperty]
    public partial string Headline { get; set; } = "Lecture de l'état…";

    [ObservableProperty]
    public partial string HeadlineDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Severity Severity { get; set; }

    [ObservableProperty]
    public partial string ServiceLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Severity ServiceSeverity { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(RestartCommand))]
    public partial ServiceState ServiceState { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(RestartCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool HasServerInfo { get; set; }

    [ObservableProperty]
    public partial string Fingerprint { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ServerDetails { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Certificates { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Database { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Devices { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>Adresses à saisir sur les agents (adresse IPv4 du réseau local et port).</summary>
    public ObservableCollection<string> Addresses { get; } = [];

    private string RawFingerprint { get; set; } = string.Empty;

    public async Task RefreshAsync()
    {
        ServiceState = service.GetState();
        (ServiceLabel, ServiceSeverity) = Formats.Service(ServiceState);
        if (!isConfigured())
        {
            (Headline, HeadlineDetail, Severity) = ("Configuration requise", "Ouvrez l'écran Configuration pour préparer la base et démarrer le serveur.", Severity.Warning);
            HasServerInfo = false;
            return;
        }

        if (ServiceState == ServiceState.NotInstalled)
        {
            (Headline, HeadlineDetail, Severity) = ("Service non installé", "Installez le serveur avec son installateur (MSI).", Severity.Error);
            HasServerInfo = false;
            return;
        }

        try
        {
            var status = await admin.GetStatusAsync(CancellationToken.None);
            Apply(status);
            (Headline, HeadlineDetail, Severity) = status.Database.Reachable
                ? ("Serveur en marche", "Les postes peuvent être enrôlés et transmettre leurs données.", Severity.Good)
                : ("Base de données injoignable", "Vérifiez que PostgreSQL est démarré.", Severity.Error);
        }
        catch (EdgeAdminException unavailable)
        {
            HasServerInfo = false;
            (Headline, HeadlineDetail, Severity) = ServiceState switch
            {
                ServiceState.Running or ServiceState.Starting => ("Serveur en démarrage ou en erreur", unavailable.Message + " Consultez le journal.", Severity.Warning),
                _ => ("Serveur arrêté", "Démarrez le service pour accepter les postes.", Severity.Error),
            };
        }
    }

    /// <summary>Organisation principale du serveur (choix par défaut de la barre latérale).</summary>
    public string? OrganizationId { get; private set; }

    private void Apply(EdgeStatus status)
    {
        HasServerInfo = true;
        OrganizationId = status.Organization.Id;
        RawFingerprint = status.Trust.AuthorityFingerprint;
        Fingerprint = Formats.Fingerprint(status.Trust.AuthorityFingerprint);
        Addresses.Clear();
        foreach (var url in status.AgentEndpoint.Urls)
        {
            Addresses.Add(Formats.AgentAddress(url));
        }

        ServerDetails = $"Version {status.Server.Version} · contrat {status.Server.ContractVersion} · organisation principale {status.Organization.Name}";
        Certificates = $"Autorité locale valide jusqu'au {Formats.Date(status.Trust.AuthorityExpiresAt)} · certificat du serveur jusqu'au {Formats.Date(status.Trust.ServerCertificateExpiresAt)}";
        Database = $"PostgreSQL {status.Database.Host}:{status.Database.Port}, base {status.Database.Name} · schéma version {status.Database.SchemaVersion}";
        Devices = $"{status.Installations.Active} poste(s) actif(s), dont {status.Installations.Online} en ligne · {status.Installations.Revoked} révoqué(s)";
    }

    private bool CanStart() => !IsBusy && ServiceState is ServiceState.Stopped;

    private bool CanStop() => !IsBusy && ServiceState is ServiceState.Running or ServiceState.Starting;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync() => ChangeAsync(service.StartAsync, "Service démarré.");

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopAsync() => ChangeAsync(service.StopAsync, "Service arrêté.");

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task RestartAsync() => ChangeAsync(
        async cancellation =>
        {
            await service.StopAsync(cancellation);
            await service.StartAsync(cancellation);
        },
        "Service redémarré.");

    [RelayCommand]
    private void CopyFingerprint()
    {
        if (RawFingerprint.Length > 0)
        {
            clipboard.SetText(RawFingerprint);
            Message = "Empreinte copiée.";
        }
    }

    [RelayCommand]
    private void CopyAddress(string address)
    {
        clipboard.SetText(address);
        Message = $"Adresse {address} copiée.";
    }

    private async Task ChangeAsync(Func<CancellationToken, Task> change, string done)
    {
        IsBusy = true;
        Message = string.Empty;
        try
        {
            await change(CancellationToken.None);
            Message = done;
        }
        catch (ServiceControlException failure)
        {
            Message = failure.Message;
        }
        finally
        {
            IsBusy = false;
            await RefreshAsync();
        }
    }
}
