using Microsoft.Extensions.Time.Testing;
using DtsMonitor.ServerManager.Desktop.Services;
using DtsMonitor.ServerManager.Desktop.ViewModels;

namespace DtsMonitor.ServerManager.Desktop.Tests;

public sealed class AlertsAndRulesTests
{
    private readonly FakeTimeProvider _time = new(Samples.Now);
    private readonly FakeAdmin _admin = new();

    [Fact]
    public async Task Les_alertes_actives_portent_le_poste_la_regle_la_gravite_et_le_compteur()
    {
        var alerts = new AlertsViewModel(_admin, _time);

        await alerts.RefreshAsync();

        Assert.Equal(["inc-1", "inc-2", "inc-3"], alerts.Items.Select(row => row.Id));
        var first = alerts.Items[0];
        Assert.Equal(("DTS-PC-0001 · PC-COMPTA-01", "Processeur surchargé", "system", "Alerte", "Ouvert", "il y a 12 min"), (first.Device, first.Rule, first.Component, first.SeverityLabel, first.StateLabel, first.Since));
        Assert.Equal("Processeur surchargé", first.Title);
        Assert.Equal(Severity.Neutral, alerts.Items[2].Severity);
        Assert.Equal(2, alerts.ActiveCount);
        Assert.Equal("2 incident(s) actif(s) · 3 affiché(s)", alerts.Summary);
        Assert.Equal("inc-1", alerts.Selected?.Id);
        Assert.Contains("94,5 %", Assert.Single(alerts.Transitions).Comment, StringComparison.Ordinal);

        alerts.ShowAll = true;
        await alerts.RefreshAsync();
        Assert.Equal(4, alerts.Items.Count);
        Assert.Equal(2, alerts.ActiveCount);
    }

    [Fact]
    public async Task Les_actions_suivent_l_etat_et_transmettent_la_revision_et_le_commentaire()
    {
        var alerts = new AlertsViewModel(_admin, _time);
        await alerts.RefreshAsync();

        Assert.True(alerts.AcknowledgeCommand.CanExecute(null));
        Assert.True(alerts.CloseCommand.CanExecute(null));
        Assert.False(alerts.ReopenCommand.CanExecute(null));
        Assert.Equal((true, true, false), (alerts.ShowAcknowledge, alerts.ShowClose, alerts.ShowReopen));
        Assert.StartsWith("Incident ouvert", alerts.StateHint, StringComparison.Ordinal);

        alerts.Comment = "Mise à jour Windows en cours";
        await alerts.AcknowledgeCommand.ExecuteAsync(null);

        Assert.Equal(("inc-1", 1L, "acknowledge", "Mise à jour Windows en cours"), _admin.Decisions[0]);
        Assert.StartsWith("Incident pris en charge.", alerts.ActionResult, StringComparison.Ordinal);
        Assert.Empty(alerts.Message);
        Assert.False(alerts.Busy);
        Assert.Empty(alerts.Comment);
        Assert.Equal("acknowledged", alerts.Selected?.State);
        Assert.False(alerts.AcknowledgeCommand.CanExecute(null));
        Assert.Equal((false, true, false), (alerts.ShowAcknowledge, alerts.ShowClose, alerts.ShowReopen));
        Assert.StartsWith("Incident pris en charge. Il reste actif", alerts.StateHint, StringComparison.Ordinal);
        Assert.Equal(2, alerts.ActiveCount);

        // La confirmation survit à l'actualisation périodique de l'écran.
        await alerts.RefreshAsync();
        Assert.StartsWith("Incident pris en charge.", alerts.ActionResult, StringComparison.Ordinal);

        alerts.Selected = alerts.Items.Single(row => row.Id == "inc-3");
        Assert.Empty(alerts.ActionResult);
        Assert.True(alerts.ReopenCommand.CanExecute(null));
        Assert.False(alerts.AcknowledgeCommand.CanExecute(null));
    }

    [Fact]
    public async Task Une_decision_sur_une_revision_depassee_est_expliquee_et_la_liste_rechargee()
    {
        var alerts = new AlertsViewModel(_admin, _time);
        await alerts.RefreshAsync();
        _admin.DecisionFailure = new EdgeAdminException("Incident modifié entre-temps (HTTP 412).", "PRECONDITION_FAILED");

        await alerts.CloseCommand.ExecuteAsync(null);

        Assert.StartsWith("L'incident a changé entre-temps", alerts.Message, StringComparison.Ordinal);
        Assert.Empty(alerts.ActionResult);
        Assert.Equal(3, alerts.Items.Count);
    }

    [Fact]
    public async Task L_actualisation_conserve_la_selection_et_le_commentaire_en_cours()
    {
        var alerts = new AlertsViewModel(_admin, _time);
        await alerts.RefreshAsync();
        alerts.Selected = alerts.Items.Single(row => row.Id == "inc-2");
        alerts.Comment = "en cours de saisie";

        await alerts.RefreshAsync();

        Assert.Equal("inc-2", alerts.Selected?.Id);
        Assert.Equal("en cours de saisie", alerts.Comment);
    }

    [Fact]
    public async Task Les_regles_se_modifient_avec_controle_des_saisies_et_creent_une_version()
    {
        var rules = new RulesViewModel(_admin);
        await rules.RefreshAsync();

        var cpu = rules.Items[0];
        Assert.Equal(("90", "80", "5", "5", "%"), (cpu.OpenThreshold, cpu.RecoveryThreshold, cpu.HoldMinutes, cpu.RecoveryMinutes, cpu.UnitLabel));
        Assert.StartsWith("Ouverture si toutes les mesures dépassent 90 %", cpu.Description, StringComparison.Ordinal);
        Assert.False(rules.Items[2].IsMeasurement);

        cpu.OpenThreshold = "abc";
        await rules.SaveCommand.ExecuteAsync(cpu);
        Assert.Contains("nombres", rules.Message, StringComparison.Ordinal);
        Assert.Empty(_admin.RuleUpdates);

        cpu.OpenThreshold = "92,5";
        cpu.Severity = "critical";
        cpu.HoldMinutes = "10";
        await rules.SaveCommand.ExecuteAsync(cpu);

        var (code, update) = Assert.Single(_admin.RuleUpdates);
        Assert.Equal("cpu.high", code);
        Assert.Equal(new RuleUpdateRequest(1, true, "critical", 600, 92.5, 80, 300), update);
        Assert.Equal(2, rules.Items[0].Rule.Version);
        Assert.Contains("version 2", rules.Message, StringComparison.Ordinal);

        var contact = rules.Items[3];
        contact.HoldMinutes = "20";
        contact.Enabled = false;
        await rules.SaveCommand.ExecuteAsync(contact);
        Assert.Equal(new RuleUpdateRequest(2, false, "warning", 1200), _admin.RuleUpdates[^1].Update);
    }

    [Fact]
    public async Task Un_refus_du_serveur_est_affiche_et_un_conflit_de_version_recharge_la_liste()
    {
        var rules = new RulesViewModel(_admin);
        await rules.RefreshAsync();
        _admin.RuleFailure = new EdgeAdminException("Requête non conforme au contrat : Le seuil de retour doit être inférieur au seuil d’ouverture. (HTTP 400).", "REQUEST_INVALID");

        await rules.SaveCommand.ExecuteAsync(rules.Items[0]);
        Assert.Contains("seuil de retour", rules.Message, StringComparison.Ordinal);

        _admin.RuleFailure = new EdgeAdminException("Conflit (HTTP 409).", "RULE_VERSION_CONFLICT");
        await rules.SaveCommand.ExecuteAsync(rules.Items[0]);
        Assert.Contains("modifiée entre-temps", rules.Message, StringComparison.Ordinal);
        Assert.Equal(4, rules.Items.Count);
    }

    [Fact]
    public void Les_etats_de_presence_et_la_sante_sont_libelles_en_francais()
    {
        var suspended = Samples.Installation("i-9", "DTS-PC-0009", "PC-9", "suspended") with { AnnouncedAt = Samples.Now.AddMinutes(-30) };
        var (label, severity) = Formats.Presence(suspended, Samples.Now);
        Assert.Equal($"En veille depuis {Samples.Now.AddMinutes(-30).ToLocalTime():HH:mm}", label);
        Assert.Equal(Severity.Neutral, severity);
        Assert.Equal(("En retard", Severity.Warning), Formats.Device("delayed"));
        Assert.Equal("Arrêté", Formats.Device("shutdown").Label);

        var alerting = suspended with { Health = "critical", ActiveIncidents = 2 };
        Assert.Equal(("2 alerte(s) dont critique", Severity.Error), Formats.Health(alerting));
        Assert.Equal(string.Empty, Formats.Health(suspended).Label);
    }

    [Fact]
    public async Task La_fiche_du_poste_presente_ses_incidents_non_clos()
    {
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();

        var detail = devices.Detail!;
        Assert.Equal(2, detail.Incidents.Count);
        Assert.Equal("Processeur — system", detail.Incidents[0].Label);
        Assert.Equal("Alerte · Ouvert · ouvert il y a 12 min", detail.Incidents[0].Value);
        Assert.Equal("1 incident(s) actif(s), 1 rétabli(s) en attente de clôture.", detail.IncidentSummary);
    }
}
