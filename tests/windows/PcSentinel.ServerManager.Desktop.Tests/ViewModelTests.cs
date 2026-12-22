using Microsoft.Extensions.Time.Testing;
using PcSentinel.Server.Common;
using PcSentinel.ServerManager.Desktop.Services;
using PcSentinel.ServerManager.Desktop.ViewModels;

namespace PcSentinel.ServerManager.Desktop.Tests;

public sealed class ViewModelTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "pcs-manager-tests", Guid.NewGuid().ToString("N"));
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
        Assert.Equal(("127.0.0.1", 5432, "postgres", "motdepasse-postgres", "pc_sentinel_edge", "pcs_edge_owner", "pcs_edge_app"), (request.Host, request.Port, request.AdminUser, request.AdminPassword, request.Database, request.OwnerUser, request.AppUser));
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
    [InlineData("5432", "8443", "8443", "pc_sentinel_edge", "x", "différents")]
    [InlineData("abc", "8443", "8444", "pc_sentinel_edge", "x", "nombres")]
    [InlineData("5432", "8443", "8444", "Base-Invalide", "x", "Nom de base")]
    [InlineData("5432", "8443", "8444", "pc_sentinel_edge", "", "mot de passe")]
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
        Assert.Equal("PCS-PC-0001 — PC-COMPTA-01", detail.Title);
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
}
