using DtsMonitor.Agent.Desktop.Services;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.Tests;

/// <summary>États types renvoyés par le service (données d'essai, clairement fictives).</summary>
internal static class Samples
{
    public static readonly DateTimeOffset Now = new(2026, 12, 21, 14, 20, 0, TimeSpan.Zero);

    public static readonly CallerIdentity StandardUser = new("POSTE-01\\utilisateur", "S-1-5-21-1", false);

    public static readonly CallerIdentity Administrator = new("POSTE-01\\technicien", "S-1-5-21-2", true);

    private static readonly SelfCheckView[] SelfCheck =
    [
        new("Compte", true, "NT SERVICE\\DtsMonitorAgent"),
        new("Base locale", true, "C:\\ProgramData\\DtsMonitor\\Agent\\agent.db, schéma version 2"),
        new("Chiffrement DPAPI", true, "aller-retour réussi"),
        new("Clé de l'agent", true, "puce TPM utilisable"),
        new("Mesures", true, "6 observation(s)"),
        new("Inventaire", false, "68 élément(s) ; disk échec : Accès refusé."),
    ];

    public static AgentStatusView NotEnrolled(CallerIdentity caller) =>
        new("0.4.11", Now.AddHours(-2), null, caller, null, null, new PolicyView(0, 30, 60, 24), null,
            [new JobView("identity", "Succeeded", "Agent non enrôlé.", [], 600, 8, false)], SelfCheck);

    public static AgentStatusView Active(CallerIdentity caller, string status = "Active") =>
        new("0.4.11", Now.AddHours(-2), null, caller,
            new InstallationView(Guid.Parse("9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d"), status, "https://192.168.1.10:8443/", "Tpm", Now.AddDays(118)),
            null,
            new PolicyView(3, 30, 60, 24),
            new OutboxView(12, 0, 0.2, "Normal", "pending", Now.AddMinutes(-15), Now.AddMinutes(-14)),
            [
                new JobView("identity", "Succeeded", "Certificat valide jusqu'au 2027-04-18 (UTC).", [], 700, 8, false),
                new JobView("measurements", "Succeeded", "6 observation(s) mise(s) en file dans 1 lot(s).", [], 42, 120, false),
                new JobView("volumes", "Succeeded", "1 observation(s) mise(s) en file dans 1 lot(s).", [], 180, 24, false),
                new JobView("inventory", "Succeeded", "Relevé de 69 élément(s) non envoyé : aucun changement.", [], 2400, 2, false),
                new JobView("delivery", "Succeeded", "0 lot(s) confirmé(s), 12 à renvoyer, 0 isolé(s).", ["Envoi interrompu : Unreachable."], 10, 480, false),
                new JobView("heartbeat", "Succeeded", "Signe de vie non reçu par le serveur.", ["Unreachable"], 20, 240, false),
            ],
            SelfCheck);

    public static MeasurementsView Measurements()
    {
        MeasurementPointView[] History(Func<int, double> value) =>
            Enumerable.Range(0, 60).Select(minute => new MeasurementPointView(Now.AddMinutes(minute - 60), value(minute))).ToArray();

        return new MeasurementsView(Now.AddHours(-2),
        [
            new("cpu.usage", "system", "percent", "valid", 23.4, Now.AddSeconds(-20), History(minute => 15 + (minute % 12 * 3))),
            new("memory.used", "system", "bytes", "valid", 5_200_000_000, Now.AddSeconds(-20), History(minute => 5_000_000_000 + (minute * 4_000_000))),
            new("memory.available", "system", "bytes", "valid", 11_700_000_000, Now.AddSeconds(-20), History(minute => 11_900_000_000 - (minute * 4_000_000))),
            new("network.rx", "Ethernet", "bytesPerSecond", "valid", 15_000, Now.AddSeconds(-20), []),
            new("network.tx", "Ethernet", "bytesPerSecond", "valid", 4_000, Now.AddSeconds(-20), []),
            new("volume.free", "C:", "bytes", "valid", 37_400_000_000, Now.AddMinutes(-3), []),
            new("gpu.usage", "gpu0", "percent", "unsupported", null, Now.AddSeconds(-20), []),
            new("temperature", "cpu0", "celsius", "unsupported", null, Now.AddSeconds(-20), []),
        ]);
    }
}

/// <summary>Service simulé pour les tests de l'interface.</summary>
internal sealed class FakeConnection : IAgentConnection
{
    public AgentStatusView? Status { get; set; }

    public Exception? Failure { get; set; }

    public Func<string, string, EnrollmentReply> OnCheck { get; set; } = (_, _) => new("ServerTrusted", "Serveur reconnu : l'empreinte correspond.");

    public Func<string, string, string, EnrollmentReply> OnEnroll { get; set; } = (_, _, _) => new("Enrolled", "Poste enrôlé directement : bien GAR-PC-0001, clé protégée par la puce TPM.");

    public List<string> Calls { get; } = [];

    public string? LastCode { get; private set; }

    public MeasurementsView Measurements { get; set; } = new(null, []);

    public Task<MeasurementsView> GetMeasurementsAsync(CancellationToken cancellationToken)
    {
        Calls.Add("measurements");
        return Failure is not null ? Task.FromException<MeasurementsView>(Failure) : Task.FromResult(Measurements);
    }

    public Task<AgentStatusView> GetStatusAsync(CancellationToken cancellationToken)
    {
        Calls.Add("status");
        return Failure is not null ? Task.FromException<AgentStatusView>(Failure) : Task.FromResult(Status!);
    }

    public Task<EnrollmentReply> CheckServerAsync(string address, string fingerprint, CancellationToken cancellationToken)
    {
        Calls.Add($"check:{address}");
        return Task.FromResult(OnCheck(address, fingerprint));
    }

    public Task<EnrollmentReply> EnrollAsync(string address, string fingerprint, string code, CancellationToken cancellationToken)
    {
        Calls.Add("enroll");
        LastCode = code;
        return Task.FromResult(OnEnroll(address, fingerprint, code));
    }

    public Task<EnrollmentReply> ResumeAsync(CancellationToken cancellationToken)
    {
        Calls.Add("resume");
        return Task.FromResult(new EnrollmentReply("Enrolled", "Poste enrôlé après reprise de la demande."));
    }
}

/// <summary>Relance élevée simulée.</summary>
internal sealed class FakeElevation(bool accept) : IElevation
{
    public string? Arguments { get; private set; }

    public bool RelaunchElevated(string arguments)
    {
        Arguments = arguments;
        return accept;
    }
}
