using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.ViewModels;

/// <summary>Contrôle affiché.</summary>
internal sealed record CheckItem(string Name, string Detail, Severity Severity);

/// <summary>Diagnostic : autodiagnostic du service et contexte de la session.</summary>
internal sealed partial class DiagnosticViewModel : ObservableObject
{
    public DiagnosticViewModel()
    {
        Session = string.Empty;
        Service = string.Empty;
    }

    [ObservableProperty]
    public partial string Session { get; set; }

    [ObservableProperty]
    public partial string Service { get; set; }

    [ObservableProperty]
    public partial string? StorageProblem { get; set; }

    public ObservableCollection<CheckItem> Checks { get; } = [];

    public void ShowUnavailable(string reason)
    {
        Service = reason;
        Session = string.Empty;
        StorageProblem = null;
        Checks.Clear();
    }

    public void Update(AgentStatusView status)
    {
        ArgumentNullException.ThrowIfNull(status);
        Session = $"{status.Caller.Name} · {(status.Caller.IsAdministrator ? "administrateur (session élevée)" : "utilisateur standard")}";
        Service = $"DTS Monitor Agent {status.ServiceVersion} · démarré le {Labels.DateTime(status.StartedAt)}";
        StorageProblem = status.StorageProblem;
        Checks.Clear();
        foreach (var check in status.SelfCheck)
        {
            Checks.Add(new CheckItem(check.Name, check.Detail, check.Succeeded ? Severity.Good : Severity.Error));
        }
    }
}
