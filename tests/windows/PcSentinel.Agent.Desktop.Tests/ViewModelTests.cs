using Microsoft.Extensions.Time.Testing;
using PcSentinel.Agent.Desktop.ViewModels;
using PcSentinel.Windows.LocalChannel;

namespace PcSentinel.Agent.Desktop.Tests;

public sealed class ViewModelTests
{
    private readonly FakeConnection _connection = new();
    private readonly FakeTimeProvider _time = new(Samples.Now);

    private MainViewModel Create(FakeElevation? elevation = null) => new(_connection, elevation ?? new FakeElevation(true), _time);

    [Fact]
    public async Task Un_service_arrete_est_signale_comme_tel_et_non_comme_une_panne_reseau()
    {
        _connection.Failure = new LocalChannelException("Le service PC Sentinel Agent ne répond pas (arrêté ou non installé).");
        var main = Create();

        await main.RefreshAsync();

        Assert.False(main.IsServiceAvailable);
        Assert.Equal("Service PC Sentinel arrêté", main.Home.Headline);
        Assert.Contains("ce n'est pas une panne du réseau", main.Home.HeadlineDetail, StringComparison.Ordinal);
        Assert.Equal(Severity.Error, main.Home.Severity);
        Assert.Empty(main.Home.Jobs);
        Assert.True(main.IsHomePage);
    }

    [Fact]
    public async Task Un_poste_non_enrole_l_indique_sans_donnees_de_transmission()
    {
        _connection.Status = Samples.NotEnrolled(Samples.StandardUser);
        var main = Create();

        await main.RefreshAsync();

        Assert.Equal("Poste non enrôlé", main.Home.Headline);
        Assert.False(main.Home.IsEnrolled);
        Assert.Null(main.Home.LastConfirmed);
        Assert.Null(main.Home.Policy);
        Assert.Equal("PC Sentinel · Poste non enrôlé", main.TrayText);
    }

    [Fact]
    public async Task Un_poste_supervise_presente_des_donnees_datees()
    {
        _connection.Status = Samples.Active(Samples.StandardUser);
        var main = Create();

        await main.RefreshAsync();

        var home = main.Home;
        Assert.Equal("Poste supervisé", home.Headline);
        Assert.Equal("Clé protégée par la puce TPM", home.KeyProtection);
        Assert.StartsWith("Certificat valide jusqu'au ", home.Certificate, StringComparison.Ordinal);
        Assert.StartsWith("Dernier envoi confirmé il y a 15 min (", home.LastConfirmed, StringComparison.Ordinal);
        Assert.StartsWith("12 lots en attente depuis il y a 14 min", home.Pending, StringComparison.Ordinal);
        Assert.Contains("file remplie à 0,2 %", home.Pending, StringComparison.Ordinal);
        Assert.Equal("Cadences : mesures 1 min · signe de vie 30 s · inventaire 24 h (politique 3)", home.Policy);
        Assert.Equal(6, home.Jobs.Count);
        var delivery = home.Jobs.Single(job => job.Name == "Envoi au serveur");
        Assert.Equal(Severity.Warning, delivery.Severity);
        Assert.Equal("Envoi interrompu : Unreachable.", delivery.Detail);
    }

    [Fact]
    public async Task Une_installation_revoquee_est_signalee()
    {
        _connection.Status = Samples.Active(Samples.StandardUser, "Revoked");
        var main = Create();

        await main.RefreshAsync();

        Assert.Equal("Installation révoquée", main.Home.Headline);
        Assert.Equal(Severity.Error, main.Home.Severity);
        Assert.Contains("remplacera", main.Enrollment.CurrentInstallation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Le_diagnostic_presente_la_session_et_chaque_controle()
    {
        _connection.Status = Samples.NotEnrolled(Samples.StandardUser);
        var main = Create();

        await main.RefreshAsync();

        Assert.Equal("POSTE-01\\utilisateur · utilisateur standard", main.Diagnostic.Session);
        Assert.Equal(6, main.Diagnostic.Checks.Count);
        Assert.Equal(Severity.Error, main.Diagnostic.Checks.Single(c => c.Name == "Inventaire").Severity);
    }

    [Fact]
    public async Task Un_utilisateur_standard_ne_peut_pas_lancer_l_enrolement_mais_peut_relancer_en_administrateur()
    {
        _connection.Status = Samples.NotEnrolled(Samples.StandardUser);
        var elevation = new FakeElevation(true);
        var main = Create(elevation);
        var relaunched = false;
        main.Enrollment.Relaunched += (_, _) => relaunched = true;
        await main.RefreshAsync();
        main.Enrollment.Address = "192.168.1.10:8443";
        main.Enrollment.Fingerprint = new string('A', 64);

        Assert.False(main.Enrollment.CheckServerCommand.CanExecute(null));
        main.Enrollment.RelaunchAsAdministratorCommand.Execute(null);

        Assert.Equal("--page enrollment", elevation.Arguments);
        Assert.True(relaunched);
    }

    [Fact]
    public async Task Une_relance_refusee_est_expliquee()
    {
        _connection.Status = Samples.NotEnrolled(Samples.StandardUser);
        var main = Create(new FakeElevation(false));
        await main.RefreshAsync();

        main.Enrollment.RelaunchAsAdministratorCommand.Execute(null);

        Assert.StartsWith("Relance annulée", main.Enrollment.Result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Le_code_n_est_demande_qu_apres_verification_du_serveur_et_il_est_efface_apres_usage()
    {
        _connection.Status = Samples.NotEnrolled(Samples.Administrator);
        var main = Create();
        await main.RefreshAsync();
        var enrollment = main.Enrollment;
        enrollment.Address = "192.168.1.10:8443";
        enrollment.Fingerprint = new string('A', 64);
        enrollment.Code = "CODE-1";

        Assert.False(enrollment.EnrollCommand.CanExecute(null));
        await enrollment.CheckServerCommand.ExecuteAsync(null);
        Assert.True(enrollment.IsServerVerified);
        Assert.True(enrollment.EnrollCommand.CanExecute(null));

        _connection.Status = Samples.Active(Samples.Administrator);
        main.NavigateCommand.Execute("enrollment");
        await enrollment.EnrollCommand.ExecuteAsync(null);

        Assert.Equal("CODE-1", _connection.LastCode);
        Assert.Equal(string.Empty, enrollment.Code);
        Assert.Equal(Severity.Good, enrollment.ResultSeverity);
        Assert.Same(main.Home, main.CurrentPage);
        Assert.Equal("Poste supervisé", main.Home.Headline);
    }

    [Fact]
    public async Task Modifier_l_adresse_annule_la_verification_du_serveur()
    {
        _connection.Status = Samples.NotEnrolled(Samples.Administrator);
        var main = Create();
        await main.RefreshAsync();
        main.Enrollment.Address = "192.168.1.10:8443";
        main.Enrollment.Fingerprint = new string('A', 64);
        await main.Enrollment.CheckServerCommand.ExecuteAsync(null);

        main.Enrollment.Address = "192.168.1.11:8443";

        Assert.False(main.Enrollment.IsServerVerified);
    }

    [Fact]
    public async Task Un_serveur_non_reconnu_bloque_l_etape_du_code()
    {
        _connection.Status = Samples.NotEnrolled(Samples.Administrator);
        _connection.OnCheck = (_, _) => new EnrollmentReply("ServerUntrusted", "Le certificat du serveur ne correspond pas à l'empreinte fournie : connexion refusée, aucun code transmis.");
        var main = Create();
        await main.RefreshAsync();
        main.Enrollment.Address = "192.168.1.10:8443";
        main.Enrollment.Fingerprint = new string('B', 64);

        await main.Enrollment.CheckServerCommand.ExecuteAsync(null);

        Assert.False(main.Enrollment.IsServerVerified);
        Assert.Equal(Severity.Error, main.Enrollment.ResultSeverity);
        Assert.DoesNotContain("enroll", _connection.Calls);
    }

    [Fact]
    public async Task Un_code_refuse_est_tout_de_meme_efface()
    {
        _connection.Status = Samples.NotEnrolled(Samples.Administrator);
        _connection.OnEnroll = (_, _, _) => new EnrollmentReply("Refused", "Demande refusée par le serveur (Forbidden (HTTP 403) INVITATION_INVALID) : un nouveau code est nécessaire.", "INVITATION_INVALID");
        var main = Create();
        await main.RefreshAsync();
        main.Enrollment.Address = "192.168.1.10:8443";
        main.Enrollment.Fingerprint = new string('A', 64);
        await main.Enrollment.CheckServerCommand.ExecuteAsync(null);
        main.Enrollment.Code = "CODE-PERIME";

        await main.Enrollment.EnrollCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, main.Enrollment.Code);
        Assert.Equal(Severity.Error, main.Enrollment.ResultSeverity);
    }

    [Fact]
    public async Task Un_refus_du_service_est_affiche_dans_l_assistant()
    {
        _connection.Status = Samples.NotEnrolled(Samples.Administrator);
        _connection.OnCheck = (_, _) => throw new LocalChannelRefusedException(LocalChannelErrors.InvalidRequest, "Empreinte invalide : 64 caractères hexadécimaux attendus (SHA-256).");
        var main = Create();
        await main.RefreshAsync();
        main.Enrollment.Address = "192.168.1.10:8443";
        main.Enrollment.Fingerprint = "abcd";

        await main.Enrollment.CheckServerCommand.ExecuteAsync(null);

        Assert.StartsWith("Empreinte invalide", main.Enrollment.Result, StringComparison.Ordinal);
        Assert.False(main.Enrollment.IsBusy);
    }

    [Fact]
    public async Task Les_performances_affichent_les_mesures_avec_leur_raison_d_absence_et_les_courbes()
    {
        _connection.Status = Samples.Active(Samples.StandardUser);
        _connection.Measurements = Samples.Measurements();
        var main = Create();

        await main.NavigateCommand.ExecuteAsync("performance");

        var performance = main.Performance;
        Assert.True(main.IsPerformancePage);
        Assert.Contains("measurements", _connection.Calls);
        Assert.Equal("Mesures du poste", performance.Headline);
        Assert.Contains(performance.Cards, card => card.Title == "Processeur" && card.Value == "23,4 %");
        Assert.Contains(performance.Cards, card => card.Title == "Mémoire" && card.Value == "5,2 Go utilisés sur 16,9 Go" && card.Detail.StartsWith("31 % utilisés", StringComparison.Ordinal));
        Assert.Contains(performance.Cards, card => card.Title == "Réseau (Ethernet)" && card.Value == "reçu 15 ko/s · envoyé 4 ko/s");
        Assert.Contains(performance.Cards, card => card.Title == "Espace libre (C:)" && card.Value == "37,4 Go");
        Assert.Contains(performance.Cards, card => card.Title == "Température (cpu0)" && card.Value == "non disponible sur ce poste" && card.Severity == Severity.Neutral);
        Assert.True(performance.HasHistory);
        Assert.Equal(60, performance.CpuPoints.Count);
        Assert.All(performance.CpuPoints, point => Assert.InRange(point.Y, 0, PerformanceViewModel.ChartHeight));
        Assert.InRange(performance.CpuPoints[^1].X, PerformanceViewModel.ChartWidth - 15, PerformanceViewModel.ChartWidth);
        Assert.StartsWith("Processeur : moyenne", performance.CpuSummary, StringComparison.Ordinal);
        Assert.Equal(60, performance.MemoryPoints.Count);
    }

    [Fact]
    public async Task Sans_mesure_les_performances_expliquent_pourquoi()
    {
        _connection.Status = Samples.NotEnrolled(Samples.StandardUser);
        var main = Create();

        await main.NavigateCommand.ExecuteAsync("performance");

        Assert.Equal("Aucune mesure pour l'instant", main.Performance.Headline);
        Assert.Contains("une fois le poste enrôlé", main.Performance.HeadlineDetail, StringComparison.Ordinal);
        Assert.Empty(main.Performance.Cards);
        Assert.False(main.Performance.HasHistory);
    }

    [Fact]
    public async Task Les_parametres_presentent_la_configuration_en_lecture_seule_et_menent_a_l_enrolement()
    {
        _connection.Status = Samples.Active(Samples.StandardUser);
        var main = Create();
        await main.RefreshAsync();
        await main.NavigateCommand.ExecuteAsync("settings");

        var settings = main.Settings;
        Assert.True(main.IsSettingsPage);
        Assert.Contains(settings.Connection, line => line.Label == "Serveur local" && line.Value == "https://192.168.1.10:8443/");
        Assert.Contains(settings.Connection, line => line.Label == "Clé de l'agent" && line.Value.StartsWith("Protégée par la puce TPM", StringComparison.Ordinal));
        Assert.Contains(settings.Collection, line => line.Label == "Origine" && line.Value == "Politique du serveur, révision 3");
        Assert.Contains(settings.Collection, line => line.Label == "Mesures" && line.Value == "toutes les 1 min");
        Assert.Contains(settings.Service, line => line.Label == "Version du service" && line.Value == "0.4.11");

        settings.ChangeServerCommand.Execute(null);
        Assert.True(main.IsEnrollmentPage);
    }

    [Fact]
    public async Task Les_parametres_d_un_poste_non_enrole_indiquent_la_politique_locale()
    {
        _connection.Status = Samples.NotEnrolled(Samples.StandardUser);
        var main = Create();

        await main.RefreshAsync();

        Assert.Contains(main.Settings.Connection, line => line.Value == "Aucun : poste non enrôlé");
        Assert.Contains(main.Settings.Collection, line => line.Value.StartsWith("Politique locale par défaut", StringComparison.Ordinal));
    }
}
