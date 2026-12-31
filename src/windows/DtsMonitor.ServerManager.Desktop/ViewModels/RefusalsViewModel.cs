using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Ligne du journal des agents inconnus.</summary>
internal sealed record RefusalRow(string Title, string Detail, string Count, string LastSeen);

/// <summary>
/// Écran « Agents inconnus » (ADR 0016, O10) : enrôlements et connexions refusés par le serveur, regroupés par
/// adresse et motif, sans aucun secret. Le serveur n'admet jamais un agent de lui-même : un poste légitime se
/// régularise avec un nouveau code d'enrôlement.
/// </summary>
internal sealed partial class RefusalsViewModel(IEdgeAdminClient admin, TimeProvider time) : ObservableObject
{
    [ObservableProperty]
    public partial IReadOnlyList<RefusalRow> Items { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; private set; } = string.Empty;

    /// <summary>L'utilisateur veut créer un code d'enrôlement pour régulariser un poste.</summary>
    public event EventHandler? EnrollRequested;

    public async Task RefreshAsync()
    {
        IReadOnlyList<RefusalItem> refusals;
        try
        {
            refusals = await admin.GetRefusalsAsync(CancellationToken.None);
            Message = string.Empty;
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
            return;
        }

        var now = time.GetUtcNow();
        var rows = refusals.Select(item => new RefusalRow(
            $"{(item.Kind == "enrollment" ? "Enrôlement refusé" : "Connexion refusée")} — {Formats.RefusalReason(item.Reason)}",
            $"Adresse {item.Address}{(item.Machine is { } machine ? $" · {machine}" : string.Empty)} · première fois {Formats.DateTime(item.FirstAt)}",
            item.Count == 1 ? "1 tentative" : $"{item.Count} tentatives",
            Formats.Ago(item.LastAt, now))).ToList();
        if (!rows.SequenceEqual(Items))
        {
            Items = rows;
        }

        Summary = refusals.Count == 0
            ? "Aucune tentative refusée ces 30 derniers jours."
            : $"{refusals.Count} source(s) de tentatives refusées ces 30 derniers jours. Le serveur n'admet jamais un agent de lui-même.";
    }

    [RelayCommand]
    private void Enroll() => EnrollRequested?.Invoke(this, EventArgs.Empty);
}
