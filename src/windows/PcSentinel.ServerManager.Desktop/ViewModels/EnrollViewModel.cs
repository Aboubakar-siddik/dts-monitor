using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.ViewModels;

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
            var invitation = await admin.CreateInvitationAsync(null, CancellationToken.None);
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
