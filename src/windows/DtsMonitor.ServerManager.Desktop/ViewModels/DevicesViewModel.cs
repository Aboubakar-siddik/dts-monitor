using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.ServerManager.Desktop.Printing;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Ligne de la liste des postes.</summary>
internal sealed record DeviceRow(
    string AssetId,
    string? InstallationId,
    string Number,
    string Name,
    string Group,
    string StateLabel,
    Severity Severity,
    string LastSeen,
    string HealthLabel = "",
    Severity HealthSeverity = Severity.Good,
    string LifecycleLabel = "",
    string Tags = "");

/// <summary>
/// Écran « Postes » (lot 5.5) : postes de l'organisation courante, avec ou sans agent ; recherche (numéro, nom, nom
/// Windows, série, adresse MAC, responsable, étiquette, référence QR) et filtres ; fiche du poste sélectionné (partie
/// parc et, s'il a un agent, détail technique, historique et révocation) ; enregistrement d'un poste sans agent.
/// </summary>
internal sealed partial class DevicesViewModel(IEdgeAdminClient admin, TimeProvider time, ILabelPrinter? printer = null) : ObservableObject
{
    private readonly ILabelPrinter _printer = printer ?? new WpfLabelPrinter();
    private static readonly Regex LabelPattern = new("^\\s*DTSM-?[0-9A-Za-z]{16}\\s*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private bool _refreshing;
    private IReadOnlyList<LocationItem> _locations = [];

    [ObservableProperty]
    public partial string Summary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial DeviceRow? Selected { get; set; }

    /// <summary>Détail technique (poste équipé d'un agent).</summary>
    [ObservableProperty]
    public partial DeviceDetailViewModel? Detail { get; set; }

    /// <summary>Partie parc de la fiche (tous les postes).</summary>
    [ObservableProperty]
    public partial AssetParcViewModel? Parc { get; set; }

    public ObservableCollection<DeviceRow> Items { get; } = [];

    // --- Recherche et filtres ------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<Choice> SiteFilters { get; private set; } = [new(null, "Tous les sites")];

    [ObservableProperty]
    public partial string? SiteFilter { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Choice> GroupFilters { get; private set; } = [new(null, "Tous les groupes")];

    [ObservableProperty]
    public partial string? GroupFilter { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Choice> TagFilters { get; private set; } = [new(null, "Toutes les étiquettes")];

    [ObservableProperty]
    public partial string? TagFilter { get; set; }

    public IReadOnlyList<Choice> LifecycleFilters { get; } =
    [
        new(null, "En service, stock et maintenance"),
        new("inService", "En service"),
        new("inStock", "En stock"),
        new("maintenance", "En maintenance"),
        new("retired", "Réformés"),
    ];

    [ObservableProperty]
    public partial string? LifecycleFilter { get; set; }

    // --- Nouveau poste sans agent --------------------------------------------------------------------------------

    [ObservableProperty]
    public partial bool IsCreatingAsset { get; set; }

    [ObservableProperty]
    public partial string NewName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? NewGroupId { get; set; }

    [ObservableProperty]
    public partial string NewSerial { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewResponsible { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewTags { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool NewInStock { get; set; } = true;

    /// <summary>Groupes actifs proposés pour un nouveau poste (« Site › Groupe »).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Choice> ActiveGroups { get; private set; } = [];

    // --- Impression des étiquettes QR (ADR 0016, O8) ---------------------------------------------------------------

    [ObservableProperty]
    public partial bool ShowPrintOptions { get; set; }

    public IReadOnlyList<Choice> PrintLayouts { get; } =
    [
        new("sheet", "Planche A4 de 21 étiquettes (63,5 × 38,1 mm)"),
        new("single", "Une étiquette par page (imprimante d'étiquettes)"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSheetLayout))]
    public partial string? PrintLayout { get; set; } = "sheet";

    public bool IsSheetLayout => PrintLayout != "single";

    /// <summary>Première case libre de la planche (1 à 21), pour réutiliser une planche entamée.</summary>
    [ObservableProperty]
    public partial string FirstSlot { get; set; } = "1";

    [RelayCommand]
    private void TogglePrintOptions() => ShowPrintOptions = !ShowPrintOptions;

    [RelayCommand]
    private Task PrintSelectedAsync() =>
        Selected is null ? Task.CompletedTask : PrintAsync([Selected.AssetId]);

    [RelayCommand]
    private Task PrintListAsync() => PrintAsync([.. Items.Select(row => row.AssetId)]);

    /// <summary>
    /// Prépare les étiquettes (l'étiquette en cours de chaque poste, émise si elle manque ; postes réformés exclus) et
    /// ouvre l'aperçu avant impression.
    /// </summary>
    private async Task PrintAsync(IReadOnlyList<string> assetIds)
    {
        if (!int.TryParse(FirstSlot.Trim(), out var slot) || slot is < 1 or > LabelDocument.SlotsPerSheet)
        {
            Message = "Case de départ : un nombre de 1 à 21 (cases numérotées de gauche à droite, puis de haut en bas).";
            return;
        }

        var labels = new List<LabelItem>();
        var issued = 0;
        try
        {
            foreach (var id in assetIds)
            {
                var asset = await admin.GetAssetAsync(id, CancellationToken.None);
                if (asset.Lifecycle == "retired")
                {
                    continue;
                }

                var label = await admin.GetLabelAsync(id, CancellationToken.None);
                if (label is null)
                {
                    label = await admin.IssueLabelAsync(id, CancellationToken.None);
                    issued++;
                }

                labels.Add(label);
            }
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
            return;
        }

        if (labels.Count == 0)
        {
            Message = "Aucune étiquette à imprimer (les postes réformés n'en reçoivent pas).";
            return;
        }

        _printer.Preview(labels, PrintLayout == "single" ? LabelLayout.SinglePerPage : LabelLayout.SheetA4x21, PrintLayout == "single" ? 1 : slot);
        if (issued > 0)
        {
            await RefreshAsync();
        }

        Message = $"{labels.Count} étiquette(s) prête(s) à imprimer" + (issued > 0 ? $", dont {issued} émise(s) à l'instant." : ".");
    }

    partial void OnSearchChanged(string value) => _ = RefreshAsync();

    partial void OnSiteFilterChanged(string? value)
    {
        GroupFilter = null;
        UpdateGroupFilters();
        _ = RefreshAsync();
    }

    partial void OnGroupFilterChanged(string? value) => _ = RefreshAsync();

    partial void OnTagFilterChanged(string? value) => _ = RefreshAsync();

    partial void OnLifecycleFilterChanged(string? value) => _ = RefreshAsync();

    /// <summary>Organisation changée : filtres remis à zéro, liste et fiche relues.</summary>
    public async Task ResetAsync()
    {
        _refreshing = true;
        try
        {
            Search = string.Empty;
            SiteFilter = null;
            GroupFilter = null;
            TagFilter = null;
            LifecycleFilter = null;
            IsCreatingAsset = false;
            Selected = null;
            Detail = null;
            Parc = null;
        }
        finally
        {
            _refreshing = false;
        }

        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (_refreshing)
        {
            return;
        }

        IReadOnlyList<AssetItem> assets;
        try
        {
            _locations = await admin.GetLocationsAsync(true, CancellationToken.None);
            var query = new AssetQuery(Search, SiteFilter, GroupFilter, TagFilter, LifecycleFilter, IncludeRetired: LifecycleFilter == "retired");
            assets = await admin.GetAssetsAsync(query, CancellationToken.None);
            await RefreshFiltersAsync();
            Message = string.Empty;
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
            return;
        }

        if (assets.Count == 0 && LabelPattern.IsMatch(Search))
        {
            await ExplainLabelAsync(Search.Trim());
        }

        var now = time.GetUtcNow();
        var selectedId = Selected?.AssetId;
        var rows = assets.Select(item =>
        {
            var (label, severity) = Formats.Presence(item, now);
            var (health, healthSeverity) = Formats.Health(item);
            return new DeviceRow(
                item.Id,
                item.InstallationId,
                item.AssetNumber,
                item.Name,
                Place(item.GroupId) ?? string.Empty,
                label,
                severity,
                item.InstallationId is null ? "jamais (sans agent)" : Formats.Ago(item.LastSeenAt, now),
                health,
                healthSeverity,
                item.Lifecycle == "inService" ? string.Empty : Formats.Lifecycle(item.Lifecycle),
                string.Join(", ", item.Tags));
        }).ToList();

        // Mise à jour sur place : seules les lignes modifiées sont remplacées, la sélection et la fiche sont conservées.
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

            Selected = Items.FirstOrDefault(row => row.AssetId == selectedId) ?? Items.FirstOrDefault();
        }
        finally
        {
            _refreshing = false;
        }

        var online = assets.Count(item => item.Agent == "online");
        var alerting = assets.Count(item => item.ActiveIncidents > 0);
        var filtered = Search.Trim().Length > 0 || SiteFilter is not null || GroupFilter is not null || TagFilter is not null || LifecycleFilter is not null;
        Summary = assets.Count == 0
            ? (filtered ? "Aucun poste ne correspond à la recherche." : "Aucun poste : créez un code dans « Enrôler un poste » ou enregistrez un poste sans agent.")
            : $"{assets.Count} poste(s) · {online} en ligne" + (alerting > 0 ? $" · {alerting} en alerte" : string.Empty);

        var selected = Selected is null ? null : assets.First(item => item.Id == Selected.AssetId);
        if (selected is null)
        {
            Detail = null;
            Parc = null;
        }
        else if (Parc?.AssetId != selected.Id)
        {
            await LoadAsync(selected);
        }
        else
        {
            Parc.SetLocations(_locations);
            Parc.Update(selected);
            await RefreshDetailAsync(selected);
        }
    }

    /// <summary>Sélectionne et charge la fiche d'un poste (identifiant de poste ou d'installation).</summary>
    public async Task LoadDetailAsync(string id)
    {
        var row = Items.FirstOrDefault(item => item.AssetId == id || item.InstallationId == id);
        if (row is null)
        {
            return;
        }

        _refreshing = true;
        try
        {
            Selected = row;
        }
        finally
        {
            _refreshing = false;
        }

        try
        {
            await LoadAsync(await admin.GetAssetAsync(row.AssetId, CancellationToken.None));
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
    }

    partial void OnSelectedChanged(DeviceRow? value)
    {
        if (_refreshing)
        {
            return;
        }

        if (value is null)
        {
            Detail = null;
            Parc = null;
            return;
        }

        if (Parc?.AssetId != value.AssetId)
        {
            _ = LoadDetailAsync(value.AssetId);
        }
    }

    private async Task LoadAsync(AssetItem asset)
    {
        try
        {
            var parc = new AssetParcViewModel(asset, _locations, admin, time);
            parc.Changed += async (_, _) => await RefreshAsync();
            parc.PrintRequested += async (_, _) => await PrintAsync([parc.AssetId]);
            Parc = parc;
            if (asset.InstallationId is { } installationId)
            {
                var detail = await admin.GetInstallationAsync(installationId, CancellationToken.None);
                var view = new DeviceDetailViewModel(detail, admin, time);
                view.Revoked += async (_, _) => await RefreshAsync();
                Detail = view;
                view.SetIncidents(await admin.GetIncidentsAsync(true, view.AssetId, CancellationToken.None));
                await view.History.LoadAsync();
            }
            else
            {
                Detail = null;
            }

            await parc.LoadAsync();
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
    }

    /// <summary>Actualise le détail technique sans le recréer ; les courbes sont relues au plus une fois par minute.</summary>
    private async Task RefreshDetailAsync(AssetItem asset)
    {
        if (Detail is not { } view || asset.InstallationId != view.InstallationId)
        {
            if (asset.InstallationId is not null)
            {
                await LoadAsync(asset);
            }

            return;
        }

        try
        {
            view.Update(await admin.GetInstallationAsync(view.InstallationId, CancellationToken.None));
            view.SetIncidents(await admin.GetIncidentsAsync(true, view.AssetId, CancellationToken.None));
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
            return;
        }

        await view.History.RefreshIfDueAsync();
    }

    [RelayCommand]
    private Task ReloadAsync() => RefreshAsync();

    [RelayCommand]
    private void BeginCreate()
    {
        IsCreatingAsset = true;
        NewName = string.Empty;
        NewSerial = string.Empty;
        NewResponsible = string.Empty;
        NewTags = string.Empty;
        NewInStock = true;
        NewGroupId = GroupFilter ?? (ActiveGroups.Count > 0 ? ActiveGroups[0].Value : null);
    }

    [RelayCommand]
    private void CancelCreate() => IsCreatingAsset = false;

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (NewName.Trim().Length == 0 || NewGroupId is null)
        {
            Message = "Saisissez le nom du poste et choisissez son groupe.";
            return;
        }

        try
        {
            var created = await admin.CreateAssetAsync(
                new AssetInput(
                    NewName.Trim(),
                    NewGroupId,
                    NewSerial.Trim().Length == 0 ? null : NewSerial.Trim(),
                    NewResponsible.Trim().Length == 0 ? null : NewResponsible.Trim(),
                    NewTags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    NewInStock ? "inStock" : "inService"),
                CancellationToken.None);
            IsCreatingAsset = false;
            await RefreshAsync();
            await LoadDetailAsync(created.Id);
            Message = $"Poste {created.AssetNumber} enregistré sans agent.";
        }
        catch (EdgeAdminException failure)
        {
            Message = ParcViewModel.Explain(failure);
        }
    }

    /// <summary>Référence QR scannée sans résultat : étiquette remplacée, d'une autre organisation ou inconnue.</summary>
    private async Task ExplainLabelAsync(string reference)
    {
        try
        {
            var resolution = await admin.LookupLabelAsync(reference, CancellationToken.None);
            Message = resolution.Status == "revoked"
                ? $"Cette étiquette a été remplacée{(resolution.RevokedAt is { } at ? $" le {Formats.DateTime(at)}" : string.Empty)} : elle désignait le poste {resolution.AssetNumber}."
                : $"Cette étiquette désigne le poste {resolution.AssetNumber}, dans une autre organisation : changez d'organisation dans la barre latérale.";
        }
        catch (EdgeAdminException)
        {
            Message = "Étiquette inconnue sur ce serveur.";
        }
    }

    private async Task RefreshFiltersAsync()
    {
        var tags = await admin.GetTagsAsync(CancellationToken.None);
        var sites = _locations.Where(item => item.Kind == "site").OrderBy(item => item.Name, StringComparer.CurrentCulture).ToList();
        SiteFilters = Same(SiteFilters, [new Choice(null, "Tous les sites"), .. sites.Select(site => new Choice(site.Id, $"{site.Name} ({site.Prefix})"))]);
        TagFilters = Same(TagFilters, [new Choice(null, "Toutes les étiquettes"), .. tags.Select(tag => new Choice(tag, tag))]);
        ActiveGroups = Same(ActiveGroups, _locations
            .Where(item => item.Kind == "group" && item.ArchivedAt is null && Parent(item)?.ArchivedAt is null)
            .Select(item => new Choice(item.Id, Place(item.Id)!))
            .OrderBy(choice => choice.Label, StringComparer.CurrentCulture)
            .ToList());
        UpdateGroupFilters();
    }

    private void UpdateGroupFilters()
    {
        var groups = _locations
            .Where(item => item.Kind == "group" && (SiteFilter is null || item.ParentId == SiteFilter))
            .Select(item => new Choice(item.Id, Place(item.Id)!))
            .OrderBy(choice => choice.Label, StringComparer.CurrentCulture);
        GroupFilters = Same(GroupFilters, [new Choice(null, "Tous les groupes"), .. groups]);
    }

    private LocationItem? Parent(LocationItem group) =>
        _locations.FirstOrDefault(item => item.Id == group.ParentId);

    private string? Place(string? groupId)
    {
        var group = _locations.FirstOrDefault(item => item.Id == groupId);
        if (group is null)
        {
            return null;
        }

        return Parent(group) is { } site ? $"{site.Name} › {group.Name}" : group.Name;
    }

    /// <summary>Garde la liste affichée si son contenu n'a pas changé (la sélection des listes déroulantes reste stable).</summary>
    private static IReadOnlyList<Choice> Same(IReadOnlyList<Choice> current, IReadOnlyList<Choice> next) =>
        current.SequenceEqual(next) ? current : next;
}
