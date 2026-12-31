using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Ligne de l'arborescence sites / groupes.</summary>
internal sealed record LocationRow(LocationItem Item, string Name, string Detail, bool IsSite, bool IsArchived)
{
    public string Id => Item.Id;
}

/// <summary>Choix d'une liste déroulante (valeur, libellé).</summary>
internal sealed record Choice(string? Value, string Label);

/// <summary>
/// Écran « Parc » (lot 5.5, ADR 0016) : organisations (création, renommage, archivage, suppression) et arborescence
/// sites → groupes de l'organisation courante, avec édition, archivage, restauration et suppression. Pas
/// d'actualisation périodique : une saisie en cours n'est jamais effacée.
/// </summary>
internal sealed partial class ParcViewModel : ObservableObject
{
    private readonly IEdgeAdminClient _admin;
    private readonly OrganizationContext _organizations;

    public ParcViewModel(IEdgeAdminClient admin, OrganizationContext organizations)
    {
        _admin = admin;
        _organizations = organizations;
        _organizations.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(OrganizationContext.Selected))
            {
                OrganizationName = _organizations.Selected?.Name ?? string.Empty;
                OnPropertyChanged(nameof(OrganizationStatus));
                OnPropertyChanged(nameof(ArchiveOrganizationLabel));
            }
        };
    }

    public OrganizationContext Organizations => _organizations;

    public ObservableCollection<LocationRow> Rows { get; } = [];

    /// <summary>Sites actifs (choix du site d'un groupe).</summary>
    public ObservableCollection<Choice> Sites { get; } = [];

    [ObservableProperty]
    public partial bool ShowArchived { get; set; }

    [ObservableProperty]
    public partial LocationRow? Selected { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Summary { get; set; } = string.Empty;

    // --- Organisation ------------------------------------------------------------------------------------------

    [ObservableProperty]
    public partial string OrganizationName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewOrganizationName { get; set; } = string.Empty;

    public string OrganizationStatus => _organizations.Selected is { } organization
        ? $"{(organization.Status == "archived" ? "Archivée" : "Active")} · {organization.SiteCount} site(s) actif(s)"
        : string.Empty;

    public string ArchiveOrganizationLabel => _organizations.IsArchived ? "Restaurer l'organisation" : "Archiver l'organisation";

    // --- Éditeur de site ou de groupe ---------------------------------------------------------------------------

    /// <summary>« site », « group » ou vide (aucun élément en cours d'édition).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingSite), nameof(IsEditingGroup), nameof(IsEditing), nameof(EditorTitle))]
    public partial string EditorKind { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorTitle), nameof(CanArchiveOrDelete))]
    public partial bool IsCreating { get; private set; }

    public bool IsEditingSite => EditorKind == "site";

    public bool IsEditingGroup => EditorKind == "group";

    public bool IsEditing => EditorKind.Length > 0;

    public bool CanArchiveOrDelete => IsEditing && !IsCreating;

    public string EditorTitle => (EditorKind, IsCreating) switch
    {
        ("site", true) => "Nouveau site",
        ("group", true) => "Nouveau groupe",
        ("site", false) => "Site",
        ("group", false) => "Groupe",
        _ => string.Empty,
    };

    [ObservableProperty]
    public partial string EditName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditPrefix { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditPrefix))]
    public partial bool PrefixLocked { get; private set; }

    public bool CanEditPrefix => !PrefixLocked;

    [ObservableProperty]
    public partial string EditTimeZone { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditLatitude { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EditLongitude { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? EditSiteId { get; set; }

    [ObservableProperty]
    public partial string ArchiveLabel { get; private set; } = "Archiver";

    /// <summary>Relit organisations et emplacements ; l'élément sélectionné reste sélectionné s'il existe encore.</summary>
    public async Task RefreshAsync()
    {
        await _organizations.RefreshAsync();
        OrganizationName = _organizations.Selected?.Name ?? string.Empty;
        OnPropertyChanged(nameof(OrganizationStatus));
        OnPropertyChanged(nameof(ArchiveOrganizationLabel));
        IReadOnlyList<LocationItem> locations;
        try
        {
            locations = await _admin.GetLocationsAsync(ShowArchived, CancellationToken.None);
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
            return;
        }

        var keep = Selected?.Id;
        Rows.Clear();
        Sites.Clear();
        foreach (var site in locations.Where(item => item.Kind == "site"))
        {
            Rows.Add(new LocationRow(
                site,
                site.Name,
                $"{site.Prefix} · {site.AssetCount} poste(s){(site.ArchivedAt is null ? string.Empty : " · archivé")}",
                IsSite: true,
                IsArchived: site.ArchivedAt is not null));
            if (site.ArchivedAt is null)
            {
                Sites.Add(new Choice(site.Id, $"{site.Name} ({site.Prefix})"));
            }

            foreach (var group in locations.Where(item => item.Kind == "group" && item.ParentId == site.Id))
            {
                Rows.Add(new LocationRow(
                    group,
                    group.Name,
                    $"{group.AssetCount} poste(s){(group.ArchivedAt is null ? string.Empty : " · archivé")}",
                    IsSite: false,
                    IsArchived: group.ArchivedAt is not null));
            }
        }

        var sites = Rows.Count(row => row.IsSite);
        Summary = sites == 0
            ? "Aucun site : créez le premier site de cette organisation (par exemple « Agence Garoua », préfixe GAR)."
            : $"{sites} site(s), {Rows.Count - sites} groupe(s)";
        Selected = Rows.FirstOrDefault(row => row.Id == keep);
        if (Selected is null && !IsCreating)
        {
            EditorKind = string.Empty;
        }
    }

    partial void OnShowArchivedChanged(bool value) => _ = RefreshAsync();

    partial void OnSelectedChanged(LocationRow? value)
    {
        if (value is null)
        {
            return;
        }

        IsCreating = false;
        var item = value.Item;
        EditorKind = value.IsSite ? "site" : "group";
        EditName = item.Name;
        EditPrefix = item.Prefix ?? string.Empty;
        PrefixLocked = item.NumbersIssued == true;
        EditTimeZone = item.TimeZone ?? string.Empty;
        EditLatitude = item.Latitude?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        EditLongitude = item.Longitude?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        EditSiteId = item.ParentId;
        ArchiveLabel = value.IsArchived ? "Restaurer" : "Archiver";
    }

    // --- Commandes : organisations ------------------------------------------------------------------------------

    [RelayCommand]
    private async Task CreateOrganizationAsync()
    {
        var name = NewOrganizationName.Trim();
        if (name.Length is 0 or > 120)
        {
            Message = "Saisissez le nom de la nouvelle organisation (120 caractères au plus).";
            return;
        }

        await RunAsync(async () =>
        {
            var created = await _admin.CreateOrganizationAsync(name, CancellationToken.None);
            NewOrganizationName = string.Empty;
            await _organizations.RefreshAsync();
            _organizations.Select(created.Id);
            await RefreshAsync();
            return $"Organisation « {created.Name} » créée, avec sa politique de collecte et ses règles d'alerte. Créez maintenant ses sites.";
        });
    }

    [RelayCommand]
    private async Task RenameOrganizationAsync()
    {
        if (_organizations.Selected is not { } organization)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _admin.RenameOrganizationAsync(organization.Id, organization.Revision, OrganizationName.Trim(), CancellationToken.None);
            await RefreshAsync();
            return "Organisation renommée.";
        });
    }

    [RelayCommand]
    private async Task ArchiveOrganizationAsync()
    {
        if (_organizations.Selected is not { } organization)
        {
            return;
        }

        var archive = organization.Status != "archived";
        await RunAsync(async () =>
        {
            await _admin.SetArchivedAsync("organizations", organization.Id, organization.Revision, archive, CancellationToken.None);
            await RefreshAsync();
            return archive ? "Organisation archivée : elle reste consultable mais ne reçoit plus de postes." : "Organisation restaurée.";
        });
    }

    [RelayCommand]
    private async Task DeleteOrganizationAsync()
    {
        if (_organizations.Selected is not { } organization)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _admin.DeleteAsync("organizations", organization.Id, organization.Revision, CancellationToken.None);
            await _organizations.RefreshAsync();
            await RefreshAsync();
            return $"Organisation « {organization.Name} » supprimée.";
        });
    }

    // --- Commandes : sites et groupes ---------------------------------------------------------------------------

    [RelayCommand]
    private void NewSite()
    {
        Selected = null;
        IsCreating = true;
        EditorKind = "site";
        EditName = string.Empty;
        EditPrefix = string.Empty;
        PrefixLocked = false;
        EditTimeZone = LocalIanaTimeZone();
        EditLatitude = string.Empty;
        EditLongitude = string.Empty;
    }

    [RelayCommand]
    private void NewGroup()
    {
        var site = Selected switch
        {
            { IsSite: true, IsArchived: false } row => row.Id,
            { IsSite: false } row => row.Item.ParentId,
            _ => Sites.FirstOrDefault()?.Value,
        };
        if (site is null)
        {
            Message = "Créez d'abord un site : chaque groupe appartient à un site.";
            return;
        }

        Selected = null;
        IsCreating = true;
        EditorKind = "group";
        EditName = string.Empty;
        EditSiteId = site;
    }

    [RelayCommand]
    private void Cancel()
    {
        IsCreating = false;
        EditorKind = string.Empty;
        Selected = null;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsEditingSite)
        {
            if (!TryCoordinates(out var latitude, out var longitude))
            {
                Message = "Coordonnées invalides : latitude entre -90 et 90, longitude entre -180 et 180, point décimal (ex. 9.3).";
                return;
            }

            var input = new SiteInput(EditName.Trim(), EditPrefix.Trim().ToUpperInvariant(), EditTimeZone.Trim(), latitude, longitude);
            await RunAsync(async () =>
            {
                var saved = IsCreating
                    ? await _admin.CreateSiteAsync(input, CancellationToken.None)
                    : await _admin.UpdateSiteAsync(Selected!.Id, Selected.Item.Revision, input, CancellationToken.None);
                IsCreating = false;
                await ReloadSelecting(saved.Id);
                return $"Site « {saved.Name} » enregistré.";
            });
        }
        else if (IsEditingGroup)
        {
            if (EditSiteId is null)
            {
                Message = "Choisissez le site du groupe.";
                return;
            }

            var input = new GroupInput(EditName.Trim(), EditSiteId);
            await RunAsync(async () =>
            {
                var saved = IsCreating
                    ? await _admin.CreateGroupAsync(input, CancellationToken.None)
                    : await _admin.UpdateGroupAsync(Selected!.Id, Selected.Item.Revision, input, CancellationToken.None);
                IsCreating = false;
                await ReloadSelecting(saved.Id);
                return $"Groupe « {saved.Name} » enregistré.";
            });
        }
    }

    [RelayCommand]
    private async Task ArchiveAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        var archive = !row.IsArchived;
        await RunAsync(async () =>
        {
            await _admin.SetArchivedAsync(row.IsSite ? "sites" : "groups", row.Id, row.Item.Revision, archive, CancellationToken.None);
            if (archive && !ShowArchived)
            {
                Selected = null;
                EditorKind = string.Empty;
            }

            await RefreshAsync();
            return archive
                ? $"« {row.Name} » archivé : masqué, il ne reçoit plus de postes ; son historique reste lisible."
                : $"« {row.Name} » restauré.";
        });
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        await RunAsync(async () =>
        {
            await _admin.DeleteAsync(row.IsSite ? "sites" : "groups", row.Id, row.Item.Revision, CancellationToken.None);
            Selected = null;
            EditorKind = string.Empty;
            await RefreshAsync();
            return $"« {row.Name} » supprimé.";
        });
    }

    private async Task ReloadSelecting(string id)
    {
        await RefreshAsync();
        Selected = Rows.FirstOrDefault(row => row.Id == id);
    }

    /// <summary>Exécute une action et affiche son résultat, ou le refus du serveur traduit en français.</summary>
    private async Task RunAsync(Func<Task<string>> action)
    {
        try
        {
            Message = await action();
        }
        catch (EdgeAdminException failure)
        {
            if (failure.Code == "PRECONDITION_FAILED")
            {
                await RefreshAsync();
            }

            Message = Explain(failure);
        }
    }

    private bool TryCoordinates(out double? latitude, out double? longitude)
    {
        latitude = null;
        longitude = null;
        var hasLatitude = EditLatitude.Trim().Length > 0;
        var hasLongitude = EditLongitude.Trim().Length > 0;
        if (!hasLatitude && !hasLongitude)
        {
            return true;
        }

        if (!hasLatitude || !hasLongitude
            || !double.TryParse(EditLatitude.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(EditLongitude.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            || lat is < -90 or > 90 || lon is < -180 or > 180)
        {
            return false;
        }

        latitude = lat;
        longitude = lon;
        return true;
    }

    /// <summary>Messages des refus métier du serveur (codes du lot 5.5).</summary>
    internal static string Explain(EdgeAdminException failure) => failure.Code switch
    {
        "PRECONDITION_FAILED" => "Cet élément a été modifié entre-temps : la liste a été relue, recommencez.",
        "PREFIX_TAKEN" => "Ce préfixe est déjà utilisé par un autre site de l'organisation.",
        "PREFIX_LOCKED" => "Des numéros de parc ont déjà été attribués avec ce préfixe : il ne peut plus changer (le nom du site, lui, peut changer).",
        "GROUP_NAME_TAKEN" => "Ce site a déjà un groupe de ce nom.",
        "GROUP_NOT_EMPTY" => "Ce groupe contient encore des postes : déplacez-les ou réformez-les avant de l'archiver.",
        "SITE_NOT_EMPTY" => "Ce site a encore des groupes actifs : archivez-les d'abord.",
        "SITE_IN_USE" or "GROUP_IN_USE" or "ORGANIZATION_IN_USE" => "Cet élément a déjà servi : archivez-le plutôt que de le supprimer (l'historique est conservé).",
        "ORGANIZATION_NOT_EMPTY" => "Archivez d'abord tous les sites de l'organisation.",
        "ORGANIZATION_PRIMARY" => "L'organisation principale du serveur ne peut être ni archivée ni supprimée.",
        "ORGANIZATION_NAME_TAKEN" => "Une organisation porte déjà ce nom.",
        "ORGANIZATION_ARCHIVED" => "Organisation archivée : restaurez-la avant de la modifier.",
        "GROUP_DEFAULT" => "Le groupe par défaut du serveur ne peut pas être supprimé ; archivez-le si besoin.",
        _ => failure.Message,
    };

    /// <summary>Fuseau horaire IANA du poste (« Africa/Douala »), pour préremplir un nouveau site.</summary>
    private static string LocalIanaTimeZone() =>
        TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out var iana) ? iana : "UTC";
}
