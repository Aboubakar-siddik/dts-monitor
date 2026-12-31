using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>
/// Partie « parc » de la fiche d'un poste (lot 5.5, ADR 0016) : identité, nom d'usage et étiquettes techniques,
/// affectation (groupe, responsable, motif), cycle de vie, étiquette QR et historique. Les écritures portent la
/// révision connue (If-Match) : un conflit relit la fiche au lieu d'écraser une autre modification.
/// </summary>
internal sealed partial class AssetParcViewModel : ObservableObject
{
    private readonly IEdgeAdminClient _admin;
    private readonly TimeProvider _time;
    private Dictionary<string, LocationItem> _locations = new(StringComparer.Ordinal);

    public AssetParcViewModel(AssetItem asset, IReadOnlyList<LocationItem> locations, IEdgeAdminClient admin, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(asset);
        _admin = admin;
        _time = time;
        AssetId = asset.Id;
        Asset = asset;
        SetLocations(locations);
        Update(asset);
        ResetEdits();
    }

    /// <summary>Le poste a été modifié (la liste doit être relue).</summary>
    public event EventHandler? Changed;

    /// <summary>L'utilisateur veut imprimer l'étiquette de ce poste.</summary>
    public event EventHandler? PrintRequested;

    [RelayCommand]
    private void Print() => PrintRequested?.Invoke(this, EventArgs.Empty);

    public string AssetId { get; }

    [ObservableProperty]
    public partial AssetItem Asset { get; private set; }

    /// <summary>Titre de la fiche d'un poste sans agent.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> Identity { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> History { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsRetired { get; private set; }

    public bool CanEdit => !IsRetired;

    [ObservableProperty]
    public partial bool HasAgent { get; private set; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    // --- Nom et étiquettes ---------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial string EditName { get; set; } = string.Empty;

    /// <summary>Étiquettes techniques séparées par des virgules.</summary>
    [ObservableProperty]
    public partial string EditTags { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditSerial { get; set; } = string.Empty;

    // --- Affectation ---------------------------------------------------------------------------------------------

    /// <summary>Groupes actifs de l'organisation (« Site › Groupe »).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Choice> Groups { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCommand))]
    public partial string? SelectedGroupId { get; set; }

    [ObservableProperty]
    public partial string EditResponsible { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCommand))]
    public partial string MoveReason { get; set; } = string.Empty;

    // --- Cycle de vie --------------------------------------------------------------------------------------------

    public IReadOnlyList<Choice> Lifecycles { get; } =
    [
        new("inService", Formats.Lifecycle("inService")),
        new("inStock", Formats.Lifecycle("inStock")),
        new("maintenance", Formats.Lifecycle("maintenance")),
        new("retired", Formats.Lifecycle("retired")),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMaintenanceTarget), nameof(IsRetireTarget))]
    [NotifyCanExecuteChangedFor(nameof(ApplyLifecycleCommand))]
    public partial string? SelectedLifecycle { get; set; }

    public bool IsMaintenanceTarget => SelectedLifecycle == "maintenance";

    public bool IsRetireTarget => SelectedLifecycle == "retired";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyLifecycleCommand))]
    public partial string LifecycleReason { get; set; } = string.Empty;

    /// <summary>Fin de maintenance prévue, « jj/mm/aaaa hh:mm » (facultative).</summary>
    [ObservableProperty]
    public partial string MaintenanceUntil { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyLifecycleCommand))]
    public partial bool ConfirmRetire { get; set; }

    // --- Étiquette QR --------------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial LabelItem? Label { get; private set; }

    [ObservableProperty]
    public partial string LabelText { get; private set; } = "Aucune étiquette émise.";

    [ObservableProperty]
    public partial string IssueLabelText { get; private set; } = "Émettre l'étiquette QR";

    /// <summary>Met à jour l'affichage (actualisation périodique) sans toucher aux saisies en cours.</summary>
    public void Update(AssetItem asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        Asset = asset;
        IsRetired = asset.Lifecycle == "retired";
        HasAgent = asset.InstallationId is not null;
        Title = $"{asset.AssetNumber} — {asset.Name}";
        var lines = new List<DetailLine>
        {
            new("Numéro de parc", asset.AssetNumber),
            new("Nom", asset.Name),
        };
        if (asset.Hostname is { Length: > 0 } hostname)
        {
            lines.Add(new("Nom Windows", hostname));
        }

        lines.Add(new("Emplacement", Place(asset.GroupId) ?? "aucun (poste réformé)"));
        lines.Add(new("Responsable", asset.Responsible ?? "non désigné"));
        var lifecycle = Formats.Lifecycle(asset.Lifecycle);
        if (asset.MaintenanceUntil is { } until)
        {
            lifecycle += $" jusqu'au {Formats.DateTime(until)}";
        }

        lines.Add(new("Cycle de vie", lifecycle));
        lines.Add(new("Étiquettes", asset.Tags.Count == 0 ? "aucune" : string.Join(", ", asset.Tags)));
        if (!HasAgent)
        {
            lines.Add(new("Numéro de série", asset.Serial ?? "non renseigné"));
            lines.Add(new("Agent", "aucun : poste enregistré à la main (créez un code de réenrôlement pour l'équiper)"));
        }

        Identity = Keep(Identity, lines);
        LabelText = asset.LabelReference is { } reference ? $"Étiquette en cours : {reference}" : "Aucune étiquette émise.";
        IssueLabelText = asset.LabelReference is null ? "Émettre l'étiquette QR" : "Remplacer l'étiquette (perdue ou abîmée)";
    }

    /// <summary>Emplacements de l'organisation : noms des groupes et liste des groupes actifs.</summary>
    public void SetLocations(IReadOnlyList<LocationItem> locations)
    {
        ArgumentNullException.ThrowIfNull(locations);
        _locations = locations.ToDictionary(item => item.Id, StringComparer.Ordinal);
        Groups = locations
            .Where(item => item.Kind == "group" && item.ArchivedAt is null
                && item.ParentId is { } site && _locations.TryGetValue(site, out var parent) && parent.ArchivedAt is null)
            .Select(item => new Choice(item.Id, Place(item.Id)!))
            .OrderBy(choice => choice.Label, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>Charge l'historique (affectations et événements) et l'étiquette en cours.</summary>
    public async Task LoadAsync()
    {
        try
        {
            var assignments = await _admin.GetAssignmentsAsync(AssetId, CancellationToken.None);
            var events = await _admin.GetAssetEventsAsync(AssetId, CancellationToken.None);
            Label = await _admin.GetLabelAsync(AssetId, CancellationToken.None);
            History = assignments
                .Select(item => (item.StartedAt, Line: new DetailLine(
                    Formats.DateTime(item.StartedAt),
                    $"Affecté à {item.SiteName} › {item.GroupName}"
                    + (item.Responsible is { } responsible ? $", responsable {responsible}" : string.Empty)
                    + $" — {item.Reason}"
                    + (item.EndedAt is { } ended ? $" (jusqu'au {Formats.DateTime(ended)})" : " (en cours)"))))
                .Concat(events.Select(item => (StartedAt: item.At, Line: new DetailLine(Formats.DateTime(item.At), Formats.AssetEvent(item)))))
                .OrderByDescending(entry => entry.StartedAt)
                .Select(entry => entry.Line)
                .ToList();
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var tags = EditTags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var serial = HasAgent || EditSerial.Trim().Length == 0 ? null : EditSerial.Trim();
        await WriteAsync(
            () => _admin.UpdateAssetAsync(AssetId, Asset.Revision, new AssetUpdate(EditName.Trim(), tags, serial), CancellationToken.None),
            "Fiche enregistrée. Le numéro de parc ne change pas.");
    }

    private bool CanMove() => CanEdit && SelectedGroupId is not null && MoveReason.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanMove))]
    private async Task MoveAsync()
    {
        var responsible = EditResponsible.Trim();
        await WriteAsync(
            () => _admin.AssignAsync(AssetId, Asset.Revision, new AssignmentInput(SelectedGroupId!, MoveReason.Trim(), responsible.Length == 0 ? null : responsible), CancellationToken.None),
            "Affectation enregistrée ; l'ancienne reste dans l'historique.");
    }

    private bool CanApplyLifecycle() =>
        CanEdit && SelectedLifecycle is not null && LifecycleReason.Trim().Length > 0 && (SelectedLifecycle != "retired" || ConfirmRetire);

    [RelayCommand(CanExecute = nameof(CanApplyLifecycle))]
    private async Task ApplyLifecycleAsync()
    {
        string? until = null;
        if (SelectedLifecycle == "maintenance" && MaintenanceUntil.Trim().Length > 0)
        {
            if (!DateTime.TryParseExact(MaintenanceUntil.Trim(), ["dd/MM/yyyy HH:mm", "dd/MM/yyyy"], Formats.French, DateTimeStyles.AssumeLocal, out var local))
            {
                Message = "Fin de maintenance : saisissez une date au format jj/mm/aaaa hh:mm.";
                return;
            }

            until = new DateTimeOffset(local).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }

        var target = SelectedLifecycle!;
        await WriteAsync(
            () => _admin.ChangeLifecycleAsync(AssetId, Asset.Revision, new LifecycleChange(target, LifecycleReason.Trim(), until), CancellationToken.None),
            target switch
            {
                "maintenance" => "Poste en maintenance : aucune nouvelle alerte" + (until is null ? "." : " jusqu'à la date prévue."),
                "retired" => "Poste réformé : son agent est révoqué ; son numéro ne sera jamais réattribué.",
                _ => $"Cycle de vie : {Formats.Lifecycle(target)}.",
            });
    }

    [RelayCommand]
    private async Task IssueLabelAsync()
    {
        try
        {
            Label = await _admin.IssueLabelAsync(AssetId, CancellationToken.None);
            Message = Asset.LabelReference is null
                ? $"Étiquette émise : {Label.Reference}."
                : $"Nouvelle étiquette {Label.Reference} ; l'ancienne est annulée (signalée « remplacée » si on la scanne).";
            Changed?.Invoke(this, EventArgs.Empty);
            await LoadAsync();
        }
        catch (EdgeAdminException failure)
        {
            Message = ParcViewModel.Explain(failure);
        }
    }

    /// <summary>Écriture avec révision : succès → fiche, saisies et historique relus ; conflit → fiche relue.</summary>
    private async Task WriteAsync(Func<Task<AssetItem>> write, string success)
    {
        try
        {
            var updated = await write();
            Update(updated);
            ResetEdits();
            Message = success;
            Changed?.Invoke(this, EventArgs.Empty);
            await LoadAsync();
        }
        catch (EdgeAdminException failure)
        {
            if (failure.Code == "PRECONDITION_FAILED")
            {
                try
                {
                    Update(await _admin.GetAssetAsync(AssetId, CancellationToken.None));
                }
                catch (EdgeAdminException)
                {
                    // La fiche sera relue à la prochaine actualisation.
                }
            }

            Message = failure.Code switch
            {
                "SERIAL_FROM_AGENT" => "Le numéro de série de ce poste est relevé par son agent : il ne se saisit pas à la main.",
                "ASSET_RETIRED" => "Ce poste est réformé : il ne se modifie plus.",
                _ => ParcViewModel.Explain(failure),
            };
        }
    }

    private void ResetEdits()
    {
        EditName = Asset.Name;
        EditTags = string.Join(", ", Asset.Tags);
        EditSerial = Asset.Serial ?? string.Empty;
        SelectedGroupId = Asset.GroupId;
        EditResponsible = Asset.Responsible ?? string.Empty;
        MoveReason = string.Empty;
        SelectedLifecycle = null;
        LifecycleReason = string.Empty;
        MaintenanceUntil = string.Empty;
        ConfirmRetire = false;
    }

    private string? Place(string? groupId)
    {
        if (groupId is null || !_locations.TryGetValue(groupId, out var group))
        {
            return null;
        }

        return group.ParentId is { } site && _locations.TryGetValue(site, out var parent)
            ? $"{parent.Name} › {group.Name}"
            : group.Name;
    }

    private static IReadOnlyList<DetailLine> Keep(IReadOnlyList<DetailLine> current, IReadOnlyList<DetailLine> next) =>
        current.SequenceEqual(next) ? current : next;

    /// <summary>Heure actuelle (pour les messages et les tests).</summary>
    internal DateTimeOffset Now => _time.GetUtcNow();
}
