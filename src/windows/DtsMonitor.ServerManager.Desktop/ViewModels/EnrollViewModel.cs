using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>
/// Écran « Enrôler un poste » : code à usage unique (15 min), adresse et empreinte à saisir dans l'interface de
/// l'agent, compte à rebours. Le code n'est affiché qu'ici et n'est jamais conservé par le gestionnaire.
/// </summary>
internal sealed partial class EnrollViewModel(IEdgeAdminClient admin, IClipboard clipboard, TimeProvider time) : ObservableObject
{
    [ObservableProperty]
    public partial bool HasCode { get; set; }

    [ObservableProperty]
    public partial string Code { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Fingerprint { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? SelectedAddress { get; set; }

    [ObservableProperty]
    public partial string Countdown { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsExpired { get; set; }

    [ObservableProperty]
    public partial string GroupName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCodeCommand))]
    public partial bool IsBusy { get; set; }

    public ObservableCollection<string> Addresses { get; } = [];

    /// <summary>Groupes actifs de l'organisation courante (« Site › Groupe »).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Choice> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial string? SelectedGroupId { get; set; }

    /// <summary>Code réservé à un poste existant (réinstallation de Windows, poste enregistré à la main).</summary>
    [ObservableProperty]
    public partial bool ForExistingAsset { get; set; }

    /// <summary>Postes sans agent actif (jamais équipés ou dont l'agent a été révoqué), non réformés.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Choice> EligibleAssets { get; private set; } = [];

    [ObservableProperty]
    public partial string? SelectedAssetId { get; set; }

    /// <summary>Relit les groupes et les postes réenrôlables de l'organisation courante.</summary>
    public async Task RefreshAsync()
    {
        try
        {
            var locations = await admin.GetLocationsAsync(false, CancellationToken.None);
            var sites = locations.Where(item => item.Kind == "site").ToDictionary(item => item.Id, StringComparer.Ordinal);
            Groups = locations
                .Where(item => item.Kind == "group" && item.ParentId is { } site && sites.ContainsKey(site))
                .Select(item => new Choice(item.Id, $"{sites[item.ParentId!].Name} › {item.Name}"))
                .OrderBy(choice => choice.Label, StringComparer.CurrentCulture)
                .ToList();
            if (SelectedGroupId is null || Groups.All(choice => choice.Value != SelectedGroupId))
            {
                SelectedGroupId = Groups.Count > 0 ? Groups[0].Value : null;
            }

            var assets = await admin.GetAssetsAsync(new AssetQuery(), CancellationToken.None);
            EligibleAssets = assets
                .Where(item => item.Agent is "notEnrolled" or "revoked" && item.Lifecycle != "retired")
                .Select(item => new Choice(item.Id, $"{item.AssetNumber} — {item.Name}"))
                .ToList();
            if (SelectedAssetId is not null && EligibleAssets.All(choice => choice.Value != SelectedAssetId))
            {
                SelectedAssetId = null;
            }
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
    }

    /// <summary>Prépare un code de réenrôlement pour un poste donné (depuis l'écran « Agents inconnus » ou une fiche).</summary>
    public void PrepareFor(string? assetId)
    {
        ForExistingAsset = assetId is not null;
        SelectedAssetId = assetId;
        HasCode = false;
    }

    private DateTimeOffset ExpiresAt { get; set; }

    private string RawFingerprint { get; set; } = string.Empty;

    /// <summary>Met à jour le compte à rebours (appelé chaque seconde).</summary>
    public void Tick()
    {
        if (!HasCode)
        {
            return;
        }

        var remaining = ExpiresAt - time.GetUtcNow();
        IsExpired = remaining <= TimeSpan.Zero;
        Countdown = IsExpired
            ? "Code expiré : créez-en un nouveau."
            : $"Valable encore {(int)remaining.TotalMinutes:00}:{remaining.Seconds:00} · utilisable une seule fois";
    }

    private bool CanCreateCode() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCreateCode))]
    private async Task CreateCodeAsync()
    {
        IsBusy = true;
        Message = string.Empty;
        try
        {
            if (ForExistingAsset && SelectedAssetId is null)
            {
                Message = "Choisissez le poste à réenrôler, ou décochez « Pour un poste existant ».";
                return;
            }

            var invitation = await admin.CreateInvitationAsync(SelectedGroupId, ForExistingAsset ? SelectedAssetId : null, CancellationToken.None);
            Code = invitation.OneTimeCode;
            ExpiresAt = invitation.ExpiresAt;
            GroupName = invitation.GroupName;
            RawFingerprint = invitation.AuthorityFingerprint;
            Fingerprint = Formats.Fingerprint(invitation.AuthorityFingerprint);
            Addresses.Clear();
            foreach (var url in invitation.ServerUrls)
            {
                Addresses.Add(Formats.AgentAddress(url));
            }

            SelectedAddress = Addresses.FirstOrDefault();
            HasCode = true;
            Tick();
            if (Addresses.Count == 0)
            {
                Message = "Aucune adresse réseau détectée : vérifiez la connexion du serveur au réseau local.";
            }
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Copy(string what)
    {
        var (value, label) = what switch
        {
            "code" => (Code, "Code"),
            "address" => (SelectedAddress ?? string.Empty, "Adresse"),
            _ => (RawFingerprint, "Empreinte"),
        };
        if (value.Length > 0)
        {
            clipboard.SetText(value);
            Message = $"{label} copié(e) dans le presse-papiers.";
        }
    }
}
