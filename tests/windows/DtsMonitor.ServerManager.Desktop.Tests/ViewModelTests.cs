using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Server.Common;
using DtsMonitor.ServerManager.Desktop.Services;
using DtsMonitor.ServerManager.Desktop.ViewModels;
using WpfPoint = System.Windows.Point;

namespace DtsMonitor.ServerManager.Desktop.Tests;

public sealed class ViewModelTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dts-manager-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(Samples.Now);
    private readonly FakeService _service = new();
    private readonly FakeAdmin _admin = new();
    private readonly FakeProvisioner _provisioner = new();
    private readonly FakeClipboard _clipboard = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private EdgePaths Paths => new(_directory);

    private SetupViewModel Setup() => new(_provisioner, _service, _admin, Paths, TimeProvider.System) { StartupWait = TimeSpan.FromSeconds(3) };

    [Fact]
    public async Task L_assistant_prepare_la_base_chiffre_les_mots_de_passe_demarre_le_service_et_attend_le_serveur()
    {
        var setup = Setup();
        var completed = false;
        var cleared = false;
        setup.Completed += (_, _) => completed = true;
        setup.PasswordCleared += (_, _) => cleared = true;
        setup.AdminPassword = "motdepasse-postgres";

        await setup.ConfigureCommand.ExecuteAsync(null);

        Assert.True(completed, string.Join(" | ", setup.Steps.Select(step => step.Text)));
        Assert.True(cleared);
        Assert.Empty(setup.AdminPassword);
        var request = Assert.Single(_provisioner.Requests);
        Assert.Equal(("127.0.0.1", 5432, "postgres", "motdepasse-postgres", "dts_monitor_edge", "pcs_edge_owner", "pcs_edge_app"), (request.Host, request.Port, request.AdminUser, request.AdminPassword, request.Database, request.OwnerUser, request.AppUser));
        Assert.Equal(32, request.OwnerPassword.Length);
        Assert.NotEqual(request.OwnerPassword, request.AppPassword);

        var config = EdgeConfigStore.Load(Paths)!;
        Assert.Equal(request.OwnerPassword, MachineSecretProtector.Unprotect(config.Database.Owner.ProtectedPassword));
        Assert.Equal(request.AppPassword, MachineSecretProtector.Unprotect(config.Database.App.ProtectedPassword));
        Assert.DoesNotContain(request.AppPassword, File.ReadAllText(Paths.ConfigFile), StringComparison.Ordinal);
        Assert.Equal(("0.0.0.0", 8443, 8444), (config.AgentEndpoint.Host, config.AgentEndpoint.Port, config.AdminEndpoint.Port));
        Assert.Equal(["start"], _service.Calls);
        Assert.Contains(setup.Steps, step => step.Text.Contains("0220 7E38", StringComparison.Ordinal));
    }

    [Fact]
    public async Task L_assistant_redemarre_un_service_deja_en_marche()
    {
        _service.State = ServiceState.Running;
        var setup = Setup();
        setup.AdminPassword = "x";

        await setup.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal(["stop", "start"], _service.Calls);
    }

    [Fact]
    public async Task Un_refus_de_PostgreSQL_arrete_l_assistant_sans_ecrire_de_configuration()
    {
        _provisioner.Result = new ProvisionResult(false, "AUTH_FAILED", "Identifiants du compte administrateur refusés par PostgreSQL.", null, false);
        var setup = Setup();
        setup.AdminPassword = "faux";

        await setup.ConfigureCommand.ExecuteAsync(null);

        Assert.Equal(Severity.Error, setup.Steps[^1].Severity);
        Assert.Contains("refusés", setup.Steps[^1].Text, StringComparison.Ordinal);
        Assert.False(File.Exists(Paths.ConfigFile));
        Assert.Empty(_service.Calls);
        Assert.Empty(setup.AdminPassword);
    }

    [Theory]
    [InlineData("5432", "8443", "8443", "dts_monitor_edge", "x", "différents")]
    [InlineData("abc", "8443", "8444", "dts_monitor_edge", "x", "nombres")]
    [InlineData("5432", "8443", "8444", "Base-Invalide", "x", "Nom de base")]
    [InlineData("5432", "8443", "8444", "dts_monitor_edge", "", "mot de passe")]
    public async Task Les_saisies_invalides_sont_refusees_avant_tout_traitement(string port, string agentPort, string adminPort, string database, string password, string expected)
    {
        var setup = Setup();
        (setup.Port, setup.AgentPort, setup.AdminPort, setup.DatabaseName, setup.AdminPassword) = (port, agentPort, adminPort, database, password);

        await setup.ConfigureCommand.ExecuteAsync(null);

        Assert.Contains(expected, Assert.Single(setup.Steps).Text, StringComparison.Ordinal);
        Assert.Empty(_provisioner.Requests);
    }

    [Fact]
    public async Task Sans_service_installe_l_assistant_le_signale()
    {
        _service.State = ServiceState.NotInstalled;
        var setup = Setup();
        setup.AdminPassword = "x";

        await setup.ConfigureCommand.ExecuteAsync(null);

        Assert.Contains("n'est pas installé", Assert.Single(setup.Steps).Text, StringComparison.Ordinal);
        Assert.Empty(_provisioner.Requests);
    }

    [Fact]
    public async Task L_etat_affiche_les_adresses_et_l_empreinte_a_saisir_sur_les_agents()
    {
        _service.State = ServiceState.Running;
        var status = new StatusViewModel(_service, _admin, _clipboard, () => true);

        await status.RefreshAsync();

        Assert.Equal(("Serveur en marche", Severity.Good), (status.Headline, status.Severity));
        Assert.Equal(["192.168.1.70:8443", "10.0.0.5:8443"], status.Addresses);
        Assert.Equal("0220 7E38 3864 706D DC50 1972 6E4C 562C 0F10 C5F5 56DC 1624 B068 0DA7 8F7D FE84", status.Fingerprint);
        Assert.Contains("2 poste(s) actif(s), dont 1 en ligne", status.Devices, StringComparison.Ordinal);
        Assert.False(status.StartCommand.CanExecute(null));
        Assert.True(status.StopCommand.CanExecute(null));

        status.CopyFingerprintCommand.Execute(null);
        Assert.Equal(Samples.Fingerprint, _clipboard.Text);
    }

    [Fact]
    public async Task L_etat_distingue_service_arrete_configuration_absente_et_base_injoignable()
    {
        _admin.Failure = new EdgeAdminException("Le serveur ne répond pas.");
        var status = new StatusViewModel(_service, _admin, _clipboard, () => true);
        await status.RefreshAsync();
        Assert.Equal(("Serveur arrêté", Severity.Error), (status.Headline, status.Severity));
        Assert.True(status.StartCommand.CanExecute(null));

        var unconfigured = new StatusViewModel(_service, _admin, _clipboard, () => false);
        await unconfigured.RefreshAsync();
        Assert.Equal("Configuration requise", unconfigured.Headline);

        _admin.Failure = null;
        _admin.Status = Samples.Status(databaseReachable: false);
        _service.State = ServiceState.Running;
        await status.RefreshAsync();
        Assert.Equal("Base de données injoignable", status.Headline);
    }

    [Fact]
    public async Task Le_code_d_enrolement_s_affiche_avec_son_compte_a_rebours_puis_expire()
    {
        var enroll = new EnrollViewModel(_admin, _clipboard, _time);

        await enroll.CreateCodeCommand.ExecuteAsync(null);

        Assert.True(enroll.HasCode);
        Assert.Equal("K7QM-2XPA-9DRT-H4WE", enroll.Code);
        Assert.Equal("192.168.1.70:8443", enroll.SelectedAddress);
        Assert.StartsWith("Valable encore 15:00", enroll.Countdown, StringComparison.Ordinal);

        _time.Advance(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(30));
        enroll.Tick();
        Assert.StartsWith("Valable encore 00:30", enroll.Countdown, StringComparison.Ordinal);

        _time.Advance(TimeSpan.FromMinutes(1));
        enroll.Tick();
        Assert.True(enroll.IsExpired);

        enroll.CopyCommand.Execute("address");
        Assert.Equal("192.168.1.70:8443", _clipboard.Text);
        enroll.CopyCommand.Execute("fingerprint");
        Assert.Equal(Samples.Fingerprint, _clipboard.Text);
    }

    [Fact]
    public async Task La_liste_des_postes_affiche_leur_etat_et_la_fiche_le_detail_lisible()
    {
        var devices = new DevicesViewModel(_admin, _time);

        await devices.RefreshAsync();
        await devices.LoadDetailAsync("i-1");

        Assert.Equal("2 poste(s) · 1 en ligne", devices.Summary);
        Assert.Equal(("En ligne", Severity.Good, "à l'instant"), (devices.Items[0].StateLabel, devices.Items[0].Severity, devices.Items[0].LastSeen));
        Assert.Equal(("Hors ligne", "il y a 3 h"), (devices.Items[1].StateLabel, devices.Items[1].LastSeen));
        var detail = devices.Detail!;
        Assert.Equal("DTS-PC-0001 — PC-COMPTA-01", detail.Title);
        Assert.Contains(detail.Hardware, line => line.Label == "Disque" && line.Value.Contains("256,1 Go", StringComparison.Ordinal) && line.Value.Contains("n° 48PS10NBT5WQ", StringComparison.Ordinal));
        Assert.Contains(detail.Hardware, line => line.Label == "Processeur" && line.Value.Contains("4 cœurs", StringComparison.Ordinal));
        Assert.Contains(detail.Measurements, line => line.Label == "Processeur (system)" && line.Value == "12,5 %");
        Assert.Contains(detail.Measurements, line => line.Label == "Mémoire disponible (system)" && line.Value == "1,9 Go");
        Assert.Contains(detail.Measurements, line => line.Label == "Température (cpu0)" && line.Value == "non disponible sur ce poste");
        Assert.StartsWith("1 logiciel(s), 1 service(s), 0 pilote(s)", detail.SoftwareSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_revocation_exige_un_motif_puis_actualise_la_liste()
    {
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();
        await devices.LoadDetailAsync("i-1");
        var detail = devices.Detail!;

        detail.BeginRevokeCommand.Execute(null);
        Assert.True(detail.IsConfirmingRevocation);
        Assert.False(detail.ConfirmRevokeCommand.CanExecute(null));
        detail.RevocationReason = "  Poste volé  ";
        Assert.True(detail.ConfirmRevokeCommand.CanExecute(null));
        await detail.ConfirmRevokeCommand.ExecuteAsync(null);

        Assert.Equal(("i-1", "Poste volé"), Assert.Single(_admin.Revocations));
        Assert.Contains("révoqué", detail.Message, StringComparison.Ordinal);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal("Révoqué", devices.Items.Single(row => row.InstallationId == "i-1").StateLabel);
    }

    [Fact]
    public void La_premiere_ouverture_conduit_a_l_assistant_puis_a_l_etat_une_fois_configure()
    {
        var first = new MainViewModel(_service, _admin, _provisioner, new FakeLogReader(), _clipboard, Paths, _time);
        Assert.Same(first.Setup, first.CurrentPage);

        Directory.CreateDirectory(_directory);
        File.WriteAllText(Paths.ConfigFile, "{}");
        var next = new MainViewModel(_service, _admin, _provisioner, new FakeLogReader(), _clipboard, Paths, _time);
        Assert.Same(next.Status, next.CurrentPage);
    }

    [Fact]
    public async Task La_conservation_des_mesures_se_regle_sans_relancer_l_assistant_et_redemarre_le_service()
    {
        var setup = Setup();
        Assert.False(setup.ApplyRetentionCommand.CanExecute(null));
        setup.AdminPassword = "x";
        setup.RetentionDays = 14;
        await setup.ConfigureCommand.ExecuteAsync(null);
        Assert.Equal(14, EdgeConfigStore.Load(Paths)!.RetentionDays);

        _service.Calls.Clear();
        setup.RetentionDays = 7;
        await setup.ApplyRetentionCommand.ExecuteAsync(null);

        Assert.Equal(7, EdgeConfigStore.Load(Paths)!.RetentionDays);
        Assert.Equal(["stop", "start"], _service.Calls);
        Assert.Contains("7 jours", setup.RetentionMessage, StringComparison.Ordinal);
        Assert.Equal(7, Setup().RetentionDays);

        _service.Calls.Clear();
        await setup.ApplyRetentionCommand.ExecuteAsync(null);
        Assert.Empty(_service.Calls);
        Assert.Contains("déjà", setup.RetentionMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task L_historique_lit_la_periode_choisie_et_se_recharge_quand_on_change_d_indicateur_ou_de_periode()
    {
        var history = new HistoryViewModel(_admin, "a-i-1", _time);

        await history.LoadAsync();

        var first = Assert.Single(_admin.SeriesRequests);
        Assert.Equal(("a-i-1", "cpu.usage", Samples.Now.AddHours(-24), Samples.Now), first);
        Assert.True(history.HasData);
        Assert.Empty(history.Message);
        Assert.Equal("100,0 %", history.MaximumLabel);
        Assert.Equal(2, history.Segments.Count);
        Assert.Contains("Système : moyenne", Assert.Single(history.Legend).Text, StringComparison.Ordinal);
        Assert.Contains("une toutes les 60 s", history.LevelLabel, StringComparison.Ordinal);

        history.SelectedMetric = history.Metrics.Single(metric => metric.Metric == "volume.free");
        history.SelectedPeriod = history.Periods.Single(period => period.Label == "7 jours");
        await history.LoadAsync();

        Assert.Equal(("a-i-1", "volume.free", Samples.Now.AddDays(-7), Samples.Now), _admin.SeriesRequests[^1]);
        Assert.Equal(2, history.Legend.Count);
        Assert.Equal(4, history.Segments.Count);
        Assert.Contains("moyenne horaire la plus haute", history.Legend[0].Text, StringComparison.Ordinal);
        Assert.StartsWith("Moyennes horaires.", history.LevelLabel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task L_historique_signale_l_absence_de_mesures_et_les_erreurs_du_serveur()
    {
        _admin.Series = (_, _, _) => [];
        var history = new HistoryViewModel(_admin, "a-i-1", _time);
        await history.LoadAsync();
        Assert.False(history.HasData);
        Assert.Equal("Aucune mesure « Processeur » reçue sur cette période.", history.Message);

        _admin.SeriesFailure = new EdgeAdminException("Le serveur ne répond pas : il est arrêté ou en cours de démarrage.");
        await history.LoadAsync();
        Assert.False(history.HasData);
        Assert.Empty(history.Segments);
        Assert.StartsWith("Le serveur ne répond pas", history.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Une_lacune_ou_un_point_sans_moyenne_interrompt_la_courbe_sans_etre_trace_comme_zero()
    {
        var start = Samples.Now.AddHours(-1);
        SeriesPoint Point(int minute, double? average) => new(start.AddMinutes(minute), 60, average is null ? 0 : 1, 1, average, "percent", "system");

        var chart = HistoryViewModel.Build(
            [Point(0, 10), Point(1, 20), Point(2, null), Point(3, 50), Point(10, 100), Point(11, 0)],
            start,
            Samples.Now);

        var curve = Assert.Single(chart.Curves);
        Assert.Equal(3, curve.Segments.Count);
        Assert.Equal(new WpfPoint[] { new(0, 126), new(10, 112) }, curve.Segments[0]);
        Assert.Equal(2, curve.Segments[1].Count);
        Assert.Equal(new WpfPoint(29.5, 70), curve.Segments[1][0]);
        Assert.True(HistoryViewModel.IsDot(curve.Segments[1]));
        Assert.False(HistoryViewModel.IsDot(curve.Segments[0]));
        Assert.Equal(new WpfPoint[] { new(100, 0), new(110, 140) }, curve.Segments[2]);
        Assert.Equal(36, curve.Average);
        Assert.Equal(100, curve.Maximum);
        Assert.Equal(100, chart.ScaleMaximum);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.7, 1)]
    [InlineData(1.3, 2)]
    [InlineData(3_200, 5_000)]
    [InlineData(120e9, 200e9)]
    public void L_echelle_verticale_s_arrondit_a_une_valeur_lisible(double peak, double expected) =>
        Assert.Equal(expected, HistoryViewModel.NiceCeiling(peak), 6);

    [Fact]
    public async Task L_actualisation_periodique_conserve_la_fiche_et_les_choix_de_l_historique()
    {
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();
        var detail = devices.Detail!;
        var history = detail.History;
        history.SelectedMetric = history.Metrics.Single(metric => metric.Metric == "volume.free");
        history.SelectedPeriod = history.Periods.Single(period => period.Label == "7 jours");
        await history.LoadAsync();
        var requests = _admin.SeriesRequests.Count;
        var rows = devices.Items.ToList();

        _time.Advance(TimeSpan.FromSeconds(5));
        await devices.RefreshAsync();

        Assert.Same(detail, devices.Detail);
        Assert.Same(history, devices.Detail!.History);
        Assert.Equal("volume.free", history.SelectedMetric.Metric);
        Assert.Equal("7 jours", history.SelectedPeriod.Label);
        Assert.Equal(requests, _admin.SeriesRequests.Count);
        Assert.Equal("i-1", devices.Selected!.InstallationId);
        Assert.Same(rows[1], devices.Items[1]);

        _time.Advance(HistoryViewModel.RefreshInterval);
        await devices.RefreshAsync();

        Assert.Equal(requests + 1, _admin.SeriesRequests.Count);
        Assert.Equal(("a-i-1", "volume.free"), (_admin.SeriesRequests[^1].AssetId, _admin.SeriesRequests[^1].Metric));
        Assert.Equal(Samples.Now.AddSeconds(5) + HistoryViewModel.RefreshInterval - TimeSpan.FromDays(7), _admin.SeriesRequests[^1].Start);
    }

    [Fact]
    public async Task L_actualisation_met_a_jour_la_fiche_sur_place_et_suit_un_poste_supprime()
    {
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();
        var detail = devices.Detail!;
        detail.RevocationReason = "motif en cours de saisie";
        _admin.Installations[0] = _admin.Installations[0] with { AgentVersion = "0.4.13" };

        await devices.RefreshAsync();

        Assert.Same(detail, devices.Detail);
        Assert.Contains(detail.Identity, line => line.Value == "0.4.13");
        Assert.Equal("motif en cours de saisie", detail.RevocationReason);

        _admin.Installations.RemoveAt(0);
        await devices.RefreshAsync();

        Assert.Single(devices.Items);
        Assert.Equal("i-2", devices.Selected!.InstallationId);
        Assert.Equal("i-2", devices.Detail!.InstallationId);
    }
}
