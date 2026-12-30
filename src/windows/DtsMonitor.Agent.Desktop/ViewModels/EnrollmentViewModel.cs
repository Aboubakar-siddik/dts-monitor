using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.Agent.Desktop.Services;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.ViewModels;

/// <summary>
/// Assistant d'enrôlement : 1) adresse et empreinte, vérifiées par le service avant toute saisie du code ;
/// 2) code d'invitation, effacé après chaque tentative. Réservé aux administrateurs : sinon, relance élevée.
/// </summary>
internal sealed partial class EnrollmentViewModel : ObservableObject
{
    private readonly IAgentConnection _connection;
    private readonly IElevation _elevation;

    public EnrollmentViewModel(IAgentConnection connection, IElevation elevation)
    {
        _connection = connection;
        _elevation = elevation;
        Address = string.Empty;
        Fingerprint = string.Empty;
        Code = string.Empty;
    }

    /// <summary>Déclenché après un enrôlement réussi, pour actualiser l'accueil.</summary>
    public event EventHandler? Enrolled;

    /// <summary>Déclenché après une relance élevée acceptée : l'instance courante doit se fermer.</summary>
    public event EventHandler? Relaunched;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckServerCommand))]
    public partial string Address { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckServerCommand))]
    public partial string Fingerprint { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnrollCommand))]
    public partial string Code { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckServerCommand), nameof(EnrollCommand), nameof(ResumeCommand))]
    public partial bool IsAdministrator { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckServerCommand), nameof(EnrollCommand), nameof(ResumeCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EnrollCommand))]
    public partial bool IsServerVerified { get; set; }

    [ObservableProperty]
    public partial bool IsServiceAvailable { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResumeCommand))]
    public partial bool HasPendingRequest { get; set; }

    [ObservableProperty]
    public partial string? CurrentInstallation { get; set; }

    [ObservableProperty]
    public partial string? Result { get; set; }

    [ObservableProperty]
    public partial Severity ResultSeverity { get; set; }

    public void UpdateContext(AgentStatusView status)
    {
        ArgumentNullException.ThrowIfNull(status);
        IsServiceAvailable = status.StorageProblem is null;
        IsAdministrator = status.Caller.IsAdministrator;
        HasPendingRequest = status.PendingEnrollment is not null;
        CurrentInstallation = status.Installation is { } installation
            ? installation.Status == "Revoked"
                ? $"Installation révoquée (serveur {installation.ServerAddress}) : un nouvel enrôlement la remplacera."
                : $"Ce poste est déjà enrôlé auprès de {installation.ServerAddress} : un nouvel enrôlement remplacera l'installation actuelle."
            : null;
    }

    public void ShowUnavailable()
    {
        IsServiceAvailable = false;
        IsAdministrator = false;
    }

    partial void OnAddressChanged(string value) => IsServerVerified = false;

    partial void OnFingerprintChanged(string value) => IsServerVerified = false;

    private bool CanCheckServer() => IsAdministrator && !IsBusy && !string.IsNullOrWhiteSpace(Address) && !string.IsNullOrWhiteSpace(Fingerprint);

    [RelayCommand(CanExecute = nameof(CanCheckServer))]
    private async Task CheckServerAsync()
    {
        var reply = await RunAsync(token => _connection.CheckServerAsync(Address.Trim(), Fingerprint.Trim(), token));
        IsServerVerified = reply?.Outcome == "ServerTrusted";
    }

    private bool CanEnroll() => IsAdministrator && !IsBusy && IsServerVerified && !string.IsNullOrWhiteSpace(Code);

    [RelayCommand(CanExecute = nameof(CanEnroll))]
    private async Task EnrollAsync()
    {
        var code = Code.Trim();
        Code = string.Empty;
        var reply = await RunAsync(token => _connection.EnrollAsync(Address.Trim(), Fingerprint.Trim(), code, token));
        if (reply?.Outcome == "Enrolled")
        {
            IsServerVerified = false;
            Enrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool CanResume() => IsAdministrator && !IsBusy && HasPendingRequest;

    [RelayCommand(CanExecute = nameof(CanResume))]
    private async Task ResumeAsync()
    {
        var reply = await RunAsync(_connection.ResumeAsync);
        if (reply?.Outcome == "Enrolled")
        {
            Enrolled?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void RelaunchAsAdministrator()
    {
        if (_elevation.RelaunchElevated("--page enrollment"))
        {
            Relaunched?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            Result = "Relance annulée : les droits administrateur sont nécessaires pour enrôler ce poste.";
            ResultSeverity = Severity.Warning;
        }
    }

    private async Task<EnrollmentReply?> RunAsync(Func<CancellationToken, Task<EnrollmentReply>> operation)
    {
        IsBusy = true;
        Result = "Opération en cours…";
        ResultSeverity = Severity.Neutral;
        try
        {
            var reply = await operation(CancellationToken.None);
            Result = reply.Message;
            ResultSeverity = reply.Outcome switch
            {
                "Enrolled" or "ServerTrusted" => Severity.Good,
                "Pending" or "NothingPending" => Severity.Warning,
                _ => Severity.Error,
            };
            return reply;
        }
        catch (LocalChannelRefusedException refused)
        {
            Result = refused.Message;
            ResultSeverity = Severity.Error;
        }
        catch (LocalChannelException unavailable)
        {
            Result = unavailable.Message;
            ResultSeverity = Severity.Error;
        }
        finally
        {
            IsBusy = false;
        }

        return null;
    }
}
