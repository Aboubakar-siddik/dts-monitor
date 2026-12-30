using System.IO;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.Server.Common;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Étape affichée pendant la configuration.</summary>
internal sealed record SetupStep(string Text, Severity Severity);

/// <summary>
/// Écran « Configuration » (assistant, G1, G2, G8) : base et rôles préparés avec le compte administrateur PostgreSQL
/// (jamais conservé), mots de passe générés et chiffrés, configuration écrite, service (re)démarré, serveur attendu.
/// </summary>
internal sealed partial class SetupViewModel : ObservableObject
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
    private readonly IProvisioner _provisioner;
    private readonly IServiceControl _service;
    private readonly IEdgeAdminClient _admin;
    private readonly EdgePaths _paths;
    private readonly TimeProvider _time;

    public SetupViewModel(IProvisioner provisioner, IServiceControl service, IEdgeAdminClient admin, EdgePaths paths, TimeProvider time)
    {
        _provisioner = provisioner;
        _service = service;
        _admin = admin;
        _paths = paths;
        _time = time;
        LoadCurrent();
    }

    /// <summary>La configuration a abouti et le serveur répond.</summary>
    public event EventHandler? Completed;

    [ObservableProperty]
    public partial string Host { get; set; } = "127.0.0.1";

    [ObservableProperty]
    public partial string Port { get; set; } = "5432";

    [ObservableProperty]
    public partial string AdminUser { get; set; } = "postgres";

    /// <summary>Mot de passe administrateur PostgreSQL, fourni par le champ masqué ; effacé après usage.</summary>
    public string AdminPassword { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DatabaseName { get; set; } = "dts_monitor_edge";

    [ObservableProperty]
    public partial string AgentPort { get; set; } = EdgeServiceInfo.DefaultAgentPort.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string AdminPort { get; set; } = EdgeServiceInfo.DefaultAdminPort.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string CurrentConfiguration { get; set; } = string.Empty;

    /// <summary>Durées de conservation proposées (jours).</summary>
    public IReadOnlyList<int> RetentionChoices { get; } = [EdgeConfig.MinRetentionDays, 14, EdgeConfig.MaxRetentionDays];

    /// <summary>Conservation des mesures brutes choisie (jours) ; les moyennes horaires et journalières restent 12 mois.</summary>
    [ObservableProperty]
    public partial int RetentionDays { get; set; } = EdgeConfig.MaxRetentionDays;

    [ObservableProperty]
    public partial string RetentionMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfigureCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyRetentionCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Délai maximal d'attente de la réponse du serveur après démarrage.</summary>
    public TimeSpan StartupWait { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>Le champ masqué doit être vidé.</summary>
    public event EventHandler? PasswordCleared;

    public ObservableCollection<SetupStep> Steps { get; } = [];

    public bool IsConfigured => File.Exists(_paths.ConfigFile);

    private bool CanConfigure() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanConfigure))]
    private async Task ConfigureAsync()
    {
        Steps.Clear();
        if (!TryReadInputs(out var port, out var agentPort, out var adminPort, out var problem))
        {
            Add(problem, Severity.Error);
            return;
        }

        IsBusy = true;
        try
        {
            if (_service.GetState() == ServiceState.NotInstalled)
            {
                Add("Le service DTS Monitor Serveur local n'est pas installé : installez le serveur (MSI), puis relancez l'assistant.", Severity.Error);
                return;
            }

            Add($"Préparation de la base {DatabaseName} sur {Host}:{port}…", Severity.Neutral);
            var ownerPassword = RandomNumberGenerator.GetString(Alphabet, 32);
            var appPassword = RandomNumberGenerator.GetString(Alphabet, 32);
            var result = await _provisioner.ProvisionAsync(
                new ProvisionRequest(Host.Trim(), port, AdminUser.Trim(), AdminPassword, DatabaseName, "pcs_edge_owner", ownerPassword, "pcs_edge_app", appPassword),
                CancellationToken.None);
            AdminPassword = string.Empty;
            PasswordCleared?.Invoke(this, EventArgs.Empty);
            if (!result.Ok)
            {
                Add(result.Message ?? "Préparation de la base impossible.", Severity.Error);
                return;
            }

            Add($"Base prête (PostgreSQL {result.ServerVersion}, {(result.DatabaseCreated ? "base créée" : "base existante conservée")}).", Severity.Good);

            EdgeConfigStore.Save(_paths, new EdgeConfig(
                new EdgeDatabaseConfig(Host.Trim(), port, DatabaseName, "edge",
                    new EdgeDatabaseRole("pcs_edge_owner", MachineSecretProtector.Protect(ownerPassword)),
                    new EdgeDatabaseRole("pcs_edge_app", MachineSecretProtector.Protect(appPassword))),
                new EdgeAgentEndpoint("0.0.0.0", agentPort),
                new EdgeAdminEndpoint(adminPort),
                RetentionDays));
            Add("Configuration enregistrée ; mots de passe chiffrés pour cette machine.", Severity.Good);

            try
            {
                if (_service.GetState() is ServiceState.Running or ServiceState.Starting)
                {
                    Add("Redémarrage du service…", Severity.Neutral);
                    await _service.StopAsync(CancellationToken.None);
                }
                else
                {
                    Add("Démarrage du service…", Severity.Neutral);
                }

                await _service.StartAsync(CancellationToken.None);
            }
            catch (ServiceControlException failure)
            {
                Add(failure.Message, Severity.Error);
                return;
            }

            var status = await WaitForServerAsync();
            if (status is null)
            {
                Add("Le serveur ne répond pas : consultez l'écran Journal.", Severity.Error);
                return;
            }

            Add($"Serveur prêt. Empreinte à saisir sur les postes : {Formats.Fingerprint(status.Trust.AuthorityFingerprint)}", Severity.Good);
            LoadCurrent();
            Completed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            AdminPassword = string.Empty;
            IsBusy = false;
        }
    }

    private bool CanApplyRetention() => !IsBusy && IsConfigured;

    /// <summary>
    /// Enregistre la conservation dans la configuration existante, sans repasser par l'assistant, puis redémarre le
    /// service s'il est en marche : les partitions sorties de la conservation sont supprimées dès le redémarrage.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplyRetention))]
    private async Task ApplyRetentionAsync()
    {
        IsBusy = true;
        try
        {
            EdgeConfig? config;
            try
            {
                config = EdgeConfigStore.Load(_paths);
            }
            catch (InvalidDataException failure)
            {
                RetentionMessage = $"Configuration illisible ({failure.Message}) : relancez l'assistant.";
                return;
            }

            if (config is null)
            {
                RetentionMessage = "Configurez d'abord le serveur.";
                return;
            }

            if ((config.RetentionDays ?? EdgeConfig.MaxRetentionDays) == RetentionDays)
            {
                RetentionMessage = $"La conservation est déjà de {RetentionDays} jours.";
                return;
            }

            EdgeConfigStore.Save(_paths, config with { RetentionDays = RetentionDays });
            if (_service.GetState() is not (ServiceState.Running or ServiceState.Starting))
            {
                RetentionMessage = $"Conservation réglée sur {RetentionDays} jours ; elle s'appliquera au prochain démarrage du serveur.";
                return;
            }

            try
            {
                await _service.StopAsync(CancellationToken.None);
                await _service.StartAsync(CancellationToken.None);
            }
            catch (ServiceControlException failure)
            {
                RetentionMessage = failure.Message;
                return;
            }

            RetentionMessage = $"Conservation réglée sur {RetentionDays} jours ; service redémarré, les mesures plus anciennes sont supprimées.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<EdgeStatus?> WaitForServerAsync()
    {
        Add("Attente du serveur (migrations, autorité locale)…", Severity.Neutral);
        var deadline = _time.GetUtcNow() + StartupWait;
        while (true)
        {
            try
            {
                return await _admin.GetStatusAsync(CancellationToken.None);
            }
            catch (EdgeAdminException) when (_time.GetUtcNow() < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), _time);
            }
            catch (EdgeAdminException)
            {
                return null;
            }
        }
    }

    private bool TryReadInputs(out int port, out int agentPort, out int adminPort, out string problem)
    {
        agentPort = adminPort = 0;
        problem = string.Empty;
        if (!TryPort(Port, out port) || !TryPort(AgentPort, out agentPort) || !TryPort(AdminPort, out adminPort))
        {
            problem = "Les ports doivent être des nombres entre 1 et 65535.";
            return false;
        }

        if (agentPort == adminPort)
        {
            problem = "Le port des agents et le port d'administration doivent être différents.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Host) || string.IsNullOrWhiteSpace(AdminUser) || AdminPassword.Length == 0)
        {
            problem = "Renseignez l'adresse de PostgreSQL, le compte administrateur et son mot de passe.";
            return false;
        }

        if (!DatabaseNamePattern().IsMatch(DatabaseName))
        {
            problem = "Nom de base invalide : lettres minuscules, chiffres et « _ » uniquement.";
            return false;
        }

        return true;
    }

    private static bool TryPort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    private void LoadCurrent()
    {
        try
        {
            var config = EdgeConfigStore.Load(_paths);
            CurrentConfiguration = config is null
                ? "Aucune configuration : première installation."
                : $"Configuration actuelle : base {config.Database.Name} sur {config.Database.Host}:{config.Database.Port}, agents sur le port {config.AgentEndpoint.Port}. Relancer l'assistant régénère les mots de passe de la base sans perdre de données.";
            if (config is not null)
            {
                Host = config.Database.Host;
                Port = config.Database.Port.ToString(CultureInfo.InvariantCulture);
                DatabaseName = config.Database.Name;
                AgentPort = config.AgentEndpoint.Port.ToString(CultureInfo.InvariantCulture);
                AdminPort = config.AdminEndpoint.Port.ToString(CultureInfo.InvariantCulture);
                RetentionDays = config.RetentionDays ?? EdgeConfig.MaxRetentionDays;
            }
        }
        catch (InvalidDataException failure)
        {
            CurrentConfiguration = $"Configuration illisible ({failure.Message}) : relancez l'assistant.";
        }

        OnPropertyChanged(nameof(IsConfigured));
        ApplyRetentionCommand.NotifyCanExecuteChanged();
    }

    private void Add(string text, Severity severity) => Steps.Add(new SetupStep(text, severity));

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")]
    private static partial Regex DatabaseNamePattern();
}
