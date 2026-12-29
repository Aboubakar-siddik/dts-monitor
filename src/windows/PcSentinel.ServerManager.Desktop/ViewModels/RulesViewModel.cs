using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.ViewModels;

/// <summary>Gravité proposée.</summary>
internal sealed record SeverityChoice(string Code, string Label);

/// <summary>Règle modifiable dans l'écran « Règles d'alerte ».</summary>
internal sealed partial class RuleRow : ObservableObject
{
    public RuleRow(RuleItem rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        Rule = rule;
        Enabled = rule.Enabled;
        Severity = rule.Severity;
        OpenThreshold = Number(rule.OpenThreshold);
        RecoveryThreshold = Number(rule.RecoveryThreshold);
        HoldMinutes = Number(rule.HoldSeconds / 60.0);
        RecoveryMinutes = Number(rule.RecoverySeconds / 60.0);
    }

    public RuleItem Rule { get; }

    public string Code => Rule.Code;

    public string Name => Rule.Name;

    public bool IsMeasurement => Rule.Kind == "measurement";

    public string UnitLabel => Rule.Unit == "celsius" ? "°C" : "%";

    /// <summary>Phrase décrivant la règle telle qu'elle est enregistrée.</summary>
    public string Description => Rule.Kind switch
    {
        "measurement" => Rule.Direction == "below"
            ? string.Create(Formats.French, $"Ouverture si toutes les mesures restent sous {Rule.OpenThreshold} {UnitLabel} pendant {Rule.HoldSeconds / 60} min ; retour quand elles dépassent {Rule.RecoveryThreshold} {UnitLabel} pendant {Rule.RecoverySeconds / 60} min.")
            : string.Create(Formats.French, $"Ouverture si toutes les mesures dépassent {Rule.OpenThreshold} {UnitLabel} pendant {Rule.HoldSeconds / 60} min ; retour quand elles restent sous {Rule.RecoveryThreshold} {UnitLabel} pendant {Rule.RecoverySeconds / 60} min."),
        "smart" => "Ouverture dès qu'un inventaire signale un disque dégradé (critique : gravité critique) ; retour quand le disque est signalé normal.",
        _ => string.Create(Formats.French, $"Ouverture si le poste est hors ligne sans annonce de veille ni d'arrêt depuis {Rule.HoldSeconds / 60} min ; retour au signe de vie suivant."),
    };

    public string VersionLabel => string.Create(Formats.French, $"Version {Rule.Version} · {Formats.DateTime(Rule.UpdatedAt)}");

    public string OpenLabel => Rule.Direction == "below" ? "Seuil d'ouverture (inférieur à)" : "Seuil d'ouverture (supérieur à)";

    public string RecoveryLabel => Rule.Direction == "below" ? "Seuil de retour (supérieur à)" : "Seuil de retour (inférieur à)";

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    public partial string Severity { get; set; }

    [ObservableProperty]
    public partial string OpenThreshold { get; set; }

    [ObservableProperty]
    public partial string RecoveryThreshold { get; set; }

    [ObservableProperty]
    public partial string HoldMinutes { get; set; }

    [ObservableProperty]
    public partial string RecoveryMinutes { get; set; }

    /// <summary>Contrôle les saisies (nombres français, durées en minutes) et prépare la modification.</summary>
    public bool TryBuild(out RuleUpdateRequest? update, out string problem)
    {
        update = null;
        problem = string.Empty;
        if (!TryMinutes(HoldMinutes, out var hold))
        {
            problem = "La durée d'observation doit être un nombre entier de minutes (1 à 1 440).";
            return false;
        }

        if (!IsMeasurement)
        {
            update = new RuleUpdateRequest(Rule.Version, Enabled, Severity, hold * 60);
            return true;
        }

        if (!TryNumber(OpenThreshold, out var open) || !TryNumber(RecoveryThreshold, out var recovery))
        {
            problem = "Les seuils doivent être des nombres (par exemple 90 ou 92,5).";
            return false;
        }

        if (!TryMinutes(RecoveryMinutes, out var recoveryMinutes))
        {
            problem = "La durée de retour doit être un nombre entier de minutes (1 à 1 440).";
            return false;
        }

        update = new RuleUpdateRequest(Rule.Version, Enabled, Severity, hold * 60, open, recovery, recoveryMinutes * 60);
        return true;
    }

    private static string Number(double? value) => value?.ToString("0.##", Formats.French) ?? string.Empty;

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace('.', ','), NumberStyles.Float, Formats.French, out value) && double.IsFinite(value);

    private static bool TryMinutes(string text, out int minutes) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out minutes) && minutes is >= 1 and <= 1440;
}

/// <summary>
/// Écran « Règles d'alerte » (lot 5.4) : seuils, durées, gravité et activation de chaque règle ; un enregistrement crée
/// une nouvelle version côté serveur (les incidents déjà ouverts gardent la version qui les a ouverts).
/// </summary>
internal sealed partial class RulesViewModel(IEdgeAdminClient admin) : ObservableObject
{
    public ObservableCollection<RuleRow> Items { get; } = [];

    public IReadOnlyList<SeverityChoice> Severities { get; } = [new("warning", "Alerte"), new("critical", "Critique")];

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    public async Task RefreshAsync()
    {
        try
        {
            var rules = await admin.GetRulesAsync(CancellationToken.None);
            Items.Clear();
            foreach (var rule in rules)
            {
                Items.Add(new RuleRow(rule));
            }

            Message = string.Empty;
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
    }

    [RelayCommand]
    private async Task SaveAsync(RuleRow? row)
    {
        if (row is null)
        {
            return;
        }

        if (!row.TryBuild(out var update, out var problem) || update is null)
        {
            Message = $"« {row.Name} » : {problem}";
            return;
        }

        try
        {
            var saved = await admin.UpdateRuleAsync(row.Code, update, CancellationToken.None);
            var index = Items.IndexOf(row);
            if (index >= 0)
            {
                Items[index] = new RuleRow(saved);
            }

            Message = saved.Version == row.Rule.Version
                ? $"« {row.Name} » : aucune modification."
                : string.Create(Formats.French, $"« {row.Name} » enregistrée (version {saved.Version}) ; prise en compte à la prochaine évaluation (moins d'une minute).");
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Code == "RULE_VERSION_CONFLICT"
                ? $"« {row.Name} » a été modifiée entre-temps : la liste est rechargée, recommencez."
                : $"« {row.Name} » : {failure.Message}";
            if (failure.Code == "RULE_VERSION_CONFLICT")
            {
                var message = Message;
                await RefreshAsync();
                Message = message;
            }
        }
    }

    [RelayCommand]
    private Task ReloadAsync() => RefreshAsync();
}
