using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>
/// Organisation courante du gestionnaire (ADR 0016, O1) : liste des organisations du serveur et choix affiché dans la
/// barre latérale. Le choix est transmis au client de l'API (en-tête X-Organization-Id) pour tous les écrans.
/// </summary>
internal sealed partial class OrganizationContext(IEdgeAdminClient admin) : ObservableObject
{
    private bool _refreshing;

    public ObservableCollection<OrganizationItem> Items { get; } = [];

    [ObservableProperty]
    public partial OrganizationItem? Selected { get; set; }

    /// <summary>L'utilisateur a choisi une autre organisation.</summary>
    public event EventHandler? Changed;

    /// <summary>Identifiant de l'organisation courante (<see langword="null"/> avant la première lecture).</summary>
    public string? CurrentId => Selected?.Id;

    /// <summary>L'organisation courante est archivée : les écrans passent en lecture seule.</summary>
    public bool IsArchived => Selected?.Status == "archived";

    /// <summary>
    /// Relit les organisations et met la liste à jour sur place ; la sélection est conservée, sinon l'organisation
    /// principale du serveur (<paramref name="preferredId"/>) ou la première organisation active est choisie.
    /// </summary>
    public async Task RefreshAsync(string? preferredId = null)
    {
        IReadOnlyList<OrganizationItem> organizations;
        try
        {
            organizations = await admin.GetOrganizationsAsync(CancellationToken.None);
        }
        catch (EdgeAdminException)
        {
            return;
        }

        var keep = Selected?.Id ?? preferredId;
        _refreshing = true;
        try
        {
            for (var index = 0; index < organizations.Count; index++)
            {
                if (index >= Items.Count)
                {
                    Items.Add(organizations[index]);
                }
                else if (Items[index] != organizations[index])
                {
                    Items[index] = organizations[index];
                }
            }

            while (Items.Count > organizations.Count)
            {
                Items.RemoveAt(Items.Count - 1);
            }

            Selected = Items.FirstOrDefault(item => item.Id == keep)
                ?? Items.FirstOrDefault(item => item.Status == "active")
                ?? Items.FirstOrDefault();
        }
        finally
        {
            _refreshing = false;
        }

        admin.OrganizationId = Selected?.Id;
        OnPropertyChanged(nameof(IsArchived));
        if (Selected?.Id != keep && keep is not null)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Sélectionne une organisation par son identifiant (après une création, par exemple).</summary>
    public void Select(string id) => Selected = Items.FirstOrDefault(item => item.Id == id) ?? Selected;

    partial void OnSelectedChanged(OrganizationItem? oldValue, OrganizationItem? newValue)
    {
        admin.OrganizationId = newValue?.Id;
        OnPropertyChanged(nameof(IsArchived));
        if (!_refreshing && oldValue?.Id != newValue?.Id)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
