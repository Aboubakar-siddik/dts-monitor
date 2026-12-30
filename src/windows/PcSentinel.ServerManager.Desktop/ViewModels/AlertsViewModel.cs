using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.ViewModels;

/// <summary>Ligne de la liste des incidents.</summary>
internal sealed record IncidentRow(
    string Id,
    string Device,
    string Rule,
    string Component,
    string SeverityLabel,
    Severity Severity,
    string State,
    string StateLabel,
    string Since,
    long Revision)
{
    /// <summary>Libellé de la liste : règle, suivie du composant quand il désigne une partie du poste (« C: », « S1 »).</summary>
    public string Title => Formats.IncidentComponent(Component) is { Length: > 0 } part ? $"{Rule} — {part}" : Rule;
}

/// <summary>Ligne de l'historique d'un incident.</summary>
internal sealed record TransitionRow(string When, string StateLabel, string Actor, string Comment);

/// <summary>
/// Écran « Alertes » (lot 5.4) : incidents actifs ou tous, historique de l'incident choisi, prise en charge, clôture
/// et réouverture avec commentaire. L'actualisation périodique met la liste à jour sur place (sélection et commentaire
/// en cours de saisie conservés) ; une décision prise sur une révision dépassée est refusée par le serveur.
/// </summary>
internal sealed partial class AlertsViewModel(IEdgeAdminClient admin, TimeProvider time) : ObservableObject
{
    private readonly Dictionary<string, string> _ruleNames = new(StringComparer.Ordinal);
    private bool _refreshing;
    private string? _loadedDetail;

    public ObservableCollection<IncidentRow> Items { get; } = [];

    /// <summary>Filtre : <see langword="false"/> = incidents non clos, <see langword="true"/> = tous.</summary>
    [ObservableProperty]
    public partial bool ShowAll { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcknowledgeCommand), nameof(CloseCommand), nameof(ReopenCommand))]
    [NotifyPropertyChangedFor(nameof(ShowAcknowledge), nameof(ShowClose), nameof(ShowReopen), nameof(StateHint))]
    public partial IncidentRow? Selected { get; set; }

    /// <summary>Seules les actions possibles dans l'état courant sont affichées (pas de bouton grisé ambigu).</summary>
    public bool ShowAcknowledge => CanAcknowledge();

    public bool ShowClose => CanClose();

    public bool ShowReopen => CanReopen();

    /// <summary>Explication de l'état courant et de ce qu'il reste à faire.</summary>
    public string StateHint => Selected?.State switch
    {
        "open" => "Incident ouvert : prenez-le en charge pour indiquer qu'il est suivi, ou clôturez-le.",
        "acknowledged" => "Incident pris en charge. Il reste actif tant que la mesure dépasse le seuil ; le serveur le passera « Rétabli » au retour à la normale. Vous pouvez aussi le clôturer.",
        "resolved" => "Incident rétabli : la mesure est revenue dans les seuils. Il sera clos automatiquement après 24 heures ; vous pouvez le clôturer ou le rouvrir dès maintenant.",
        "closed" => "Incident clos. Rouvrez-le si le problème n'est pas réglé.",
        _ => string.Empty,
    };

    /// <summary>Résultat de la dernière décision, affiché sous les boutons et conservé par l'actualisation périodique.</summary>
    [ObservableProperty]
    public partial string ActionResult { get; private set; } = string.Empty;

    /// <summary>Une décision est en cours d'envoi au serveur.</summary>
    [ObservableProperty]
    public partial bool Busy { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<TransitionRow> Transitions { get; private set; } = [];

    [ObservableProperty]
    public partial string Comment { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    /// <summary>Incidents ouverts ou pris en charge (pastille du menu).</summary>
    [ObservableProperty]
    public partial int ActiveCount { get; private set; }

    partial void OnShowAllChanged(bool value) => _ = RefreshAsync();

    partial void OnSelectedChanged(IncidentRow? value)
    {
        if (_refreshing)
        {
            return;
        }

        Comment = string.Empty;
        ActionResult = string.Empty;
        _ = LoadDetailAsync(value);
    }

    /// <summary>Compte des incidents actifs seulement (écran non affiché).</summary>
    public async Task RefreshCountAsync()
    {
        try
        {
            var active = await admin.GetIncidentsAsync(true, null, CancellationToken.None);
            ActiveCount = active.Count(incident => incident.State is "open" or "acknowledged");
        }
        catch (EdgeAdminException)
        {
            // Le compteur reste inchangé ; l'écran État signale déjà un serveur injoignable.
        }
    }

    /// <summary>Liste, compteur et historique de l'incident sélectionné.</summary>
    public async Task RefreshAsync()
    {
        IReadOnlyList<IncidentItem> incidents;
        IReadOnlyList<InstallationSummary> installations;
        try
        {
            incidents = await admin.GetIncidentsAsync(!ShowAll, null, CancellationToken.None);
            installations = await admin.GetInstallationsAsync(CancellationToken.None);
            if (incidents.Any(incident => !_ruleNames.ContainsKey(incident.RuleCode)))
            {
                foreach (var rule in await admin.GetRulesAsync(CancellationToken.None))
                {
                    _ruleNames[rule.Code] = rule.Name;
                }
            }
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
            return;
        }

        var now = time.GetUtcNow();
        var devices = installations
            .GroupBy(item => item.AssetId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => $"{group.First().AssetNumber} · {group.First().AssetName}", StringComparer.Ordinal);
        var rows = incidents.Select(incident =>
        {
            var (severityLabel, severity) = Formats.IncidentSeverity(incident.Severity);
            return new IncidentRow(
                incident.Id,
                devices.GetValueOrDefault(incident.AssetId, "Poste inconnu"),
                _ruleNames.GetValueOrDefault(incident.RuleCode, Formats.Category(incident.Category)),
                incident.Component,
                severityLabel,
                incident.State is "resolved" or "closed" ? Severity.Neutral : severity,
                incident.State,
                Formats.IncidentState(incident.State),
                Formats.Ago(incident.OpenedAt, now),
                incident.Revision);
        }).ToList();

        var selectedId = Selected?.Id;
        _refreshing = true;
        try
        {
            for (var index = 0; index < rows.Count; index++)
            {
                if (index >= Items.Count)
                {
                    Items.Add(rows[index]);
                }
                else if (Items[index] != rows[index])
                {
                    Items[index] = rows[index];
                }
            }

            while (Items.Count > rows.Count)
            {
                Items.RemoveAt(Items.Count - 1);
            }

            Selected = Items.FirstOrDefault(row => row.Id == selectedId) ?? Items.FirstOrDefault();
        }
        finally
        {
            _refreshing = false;
        }

        ActiveCount = ShowAll
            ? (await SafeActiveAsync()) ?? ActiveCount
            : incidents.Count(incident => incident.State is "open" or "acknowledged");
        Summary = rows.Count == 0
            ? (ShowAll ? "Aucun incident enregistré." : "Aucun incident en cours : tous les postes sont dans les seuils.")
            : $"{ActiveCount} incident(s) actif(s) · {rows.Count} affiché(s)";
        Message = string.Empty;

        var key = Selected is null ? null : $"{Selected.Id}:{Selected.Revision}";
        if (key != _loadedDetail)
        {
            await LoadDetailAsync(Selected);
        }
    }

    private async Task<int?> SafeActiveAsync()
    {
        try
        {
            var active = await admin.GetIncidentsAsync(true, null, CancellationToken.None);
            return active.Count(incident => incident.State is "open" or "acknowledged");
        }
        catch (EdgeAdminException)
        {
            return null;
        }
    }

    private async Task LoadDetailAsync(IncidentRow? row)
    {
        if (row is null)
        {
            Transitions = [];
            _loadedDetail = null;
            return;
        }

        try
        {
            var detail = await admin.GetIncidentAsync(row.Id, CancellationToken.None);
            Transitions = detail.Transitions
                .OrderByDescending(transition => transition.Revision)
                .Select(transition => new TransitionRow(
                    Formats.DateTime(transition.At),
                    Formats.IncidentState(transition.State),
                    Formats.Actor(transition.Actor),
                    transition.Comment ?? string.Empty))
                .ToList();
            _loadedDetail = $"{row.Id}:{row.Revision}";
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
    }

    private bool CanAcknowledge() => Selected?.State == "open";

    private bool CanClose() => Selected is { State: not "closed" };

    private bool CanReopen() => Selected?.State is "resolved" or "closed";

    [RelayCommand(CanExecute = nameof(CanAcknowledge))]
    private Task AcknowledgeAsync() => DecideAsync("acknowledge", "Incident pris en charge.");

    [RelayCommand(CanExecute = nameof(CanClose))]
    private Task CloseAsync() => DecideAsync("close", "Incident clos.");

    [RelayCommand(CanExecute = nameof(CanReopen))]
    private Task ReopenAsync() => DecideAsync("reopen", "Incident rouvert.");

    [RelayCommand]
    private Task ReloadAsync() => RefreshAsync();

    private async Task DecideAsync(string action, string done)
    {
        if (Selected is not { } row)
        {
            return;
        }

        if (Comment.Length > 500)
        {
            Message = "Le commentaire est limité à 500 caractères.";
            return;
        }

        Busy = true;
        ActionResult = "Envoi de la décision au serveur…";
        string? result = null;
        string? failureText = null;
        try
        {
            await admin.ChangeIncidentAsync(row.Id, row.Revision, action, Comment, CancellationToken.None);
            Comment = string.Empty;
            result = $"{done} ({Formats.DateTime(time.GetUtcNow())})";
        }
        catch (EdgeAdminException failure)
        {
            failureText = failure.Code switch
            {
                "PRECONDITION_FAILED" => "L'incident a changé entre-temps (décision du serveur ou d'une autre console) : vérifiez son état puis recommencez.",
                "INCIDENT_DUPLICATE" => "Impossible de rouvrir : un autre incident est déjà actif pour ce poste, cette règle et ce composant.",
                _ => failure.Message,
            };
        }

        finally
        {
            Busy = false;
        }

        await RefreshAsync();
        ActionResult = result ?? string.Empty;
        if (failureText is not null)
        {
            Message = failureText;
        }
    }
}
