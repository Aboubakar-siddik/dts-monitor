using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcSentinel.Windows.LocalChannel;

/// <summary>Constantes du protocole local (version 1).</summary>
public static class LocalChannelProtocol
{
    /// <summary>Version du protocole.</summary>
    public const int Version = 1;

    /// <summary>Nom du canal nommé.</summary>
    public const string PipeName = "PcSentinel.Agent.v1";

    /// <summary>Taille maximale d'un message (requête ou réponse).</summary>
    public const int MaxMessageBytes = 256 * 1024;

    /// <summary>Lecture de l'état du poste (tout utilisateur connecté).</summary>
    public const string GetStatus = "status.get";

    /// <summary>Vérification d'un serveur et de son empreinte (administrateur).</summary>
    public const string CheckServer = "server.check";

    /// <summary>Enrôlement avec un code d'invitation (administrateur).</summary>
    public const string StartEnrollment = "enrollment.start";

    /// <summary>Reprise d'une demande d'enrôlement en attente (administrateur).</summary>
    public const string ResumeEnrollment = "enrollment.resume";

    /// <summary>Mesures récentes du poste (tout utilisateur connecté ; ajout rétrocompatible de la tâche 4.11 partie 2).</summary>
    public const string GetMeasurements = "measurements.get";
}

/// <summary>Codes d'erreur du protocole local.</summary>
public static class LocalChannelErrors
{
    /// <summary>Opération réservée à un administrateur (session élevée).</summary>
    public const string Forbidden = "forbidden";

    /// <summary>Requête mal formée.</summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary>Version du protocole non prise en charge.</summary>
    public const string UnsupportedVersion = "unsupported_version";

    /// <summary>Type de requête inconnu.</summary>
    public const string UnknownType = "unknown_type";

    /// <summary>Service en cours de démarrage ou stockage indisponible.</summary>
    public const string Unavailable = "unavailable";

    /// <summary>Erreur interne du service.</summary>
    public const string Internal = "internal";
}

/// <summary>Requête de l'interface.</summary>
/// <param name="Version">Version du protocole.</param>
/// <param name="Type">Type de requête.</param>
/// <param name="Payload">Contenu, selon le type.</param>
public sealed record LocalRequest(int Version, string Type, JsonElement? Payload = null);

/// <summary>Réponse du service.</summary>
/// <param name="Version">Version du protocole.</param>
/// <param name="Ok">Requête traitée.</param>
/// <param name="Error">Code d'erreur (<see cref="LocalChannelErrors"/>).</param>
/// <param name="Message">Message lisible, sans secret.</param>
/// <param name="Payload">Contenu, selon le type.</param>
public sealed record LocalResponse(int Version, bool Ok, string? Error = null, string? Message = null, JsonElement? Payload = null)
{
    /// <summary>Crée une réponse réussie.</summary>
    /// <typeparam name="T">Type du contenu.</typeparam>
    /// <param name="payload">Contenu.</param>
    /// <returns>Réponse.</returns>
    public static LocalResponse Success<T>(T payload) =>
        new(LocalChannelProtocol.Version, true, Payload: JsonSerializer.SerializeToElement(payload, typeof(T), LocalChannelJson.Default));

    /// <summary>Crée une réponse d'échec.</summary>
    /// <param name="error">Code d'erreur.</param>
    /// <param name="message">Message lisible.</param>
    /// <returns>Réponse.</returns>
    public static LocalResponse Failure(string error, string message) => new(LocalChannelProtocol.Version, false, error, message);
}

/// <summary>Identité Windows de l'appelant, établie par le service (jamais transmise par l'interface).</summary>
/// <param name="Name">Compte Windows.</param>
/// <param name="Sid">Identifiant de sécurité.</param>
/// <param name="IsAdministrator">Session élevée membre des Administrateurs.</param>
public sealed record CallerIdentity(string Name, string? Sid, bool IsAdministrator);

/// <summary>Serveur à vérifier.</summary>
/// <param name="Address">Adresse saisie.</param>
/// <param name="Fingerprint">Empreinte saisie.</param>
public sealed record ServerCheckRequest(string Address, string Fingerprint);

/// <summary>Demande d'enrôlement ; le code n'est jamais conservé par le service.</summary>
/// <param name="Address">Adresse saisie.</param>
/// <param name="Fingerprint">Empreinte saisie.</param>
/// <param name="Code">Code d'invitation.</param>
public sealed record EnrollmentStartRequest(string Address, string Fingerprint, string Code);

/// <summary>Résultat d'une opération d'enrôlement.</summary>
/// <param name="Outcome">Issue (Enrolled, ServerTrusted, Pending, ServerUntrusted, ServerUnreachable, Refused, InvalidResponse, NothingPending).</param>
/// <param name="Message">Message lisible.</param>
/// <param name="Code">Code d'erreur du serveur, le cas échéant.</param>
public sealed record EnrollmentReply(string Outcome, string Message, string? Code = null);

/// <summary>Installation courante.</summary>
/// <param name="Id">Identifiant.</param>
/// <param name="Status">Active ou Revoked.</param>
/// <param name="ServerAddress">Adresse du serveur local.</param>
/// <param name="KeyProtection">Tpm ou Software.</param>
/// <param name="CertificateExpiresAt">Échéance du certificat.</param>
public sealed record InstallationView(Guid Id, string Status, string ServerAddress, string KeyProtection, DateTimeOffset CertificateExpiresAt);

/// <summary>Demande d'enrôlement en attente de réponse.</summary>
/// <param name="RequestId">Référence.</param>
/// <param name="ServerAddress">Adresse du serveur.</param>
/// <param name="CreatedAt">Date de la demande.</param>
public sealed record PendingEnrollmentView(Guid RequestId, string ServerAddress, DateTimeOffset CreatedAt);

/// <summary>Politique de collecte en vigueur.</summary>
/// <param name="Revision">Révision (0 = politique locale).</param>
/// <param name="HeartbeatSeconds">Signe de vie.</param>
/// <param name="SampleSeconds">Mesures.</param>
/// <param name="InventoryHours">Inventaire.</param>
public sealed record PolicyView(long Revision, int HeartbeatSeconds, int SampleSeconds, int InventoryHours);

/// <summary>File d'envoi.</summary>
/// <param name="Pending">Lots en attente.</param>
/// <param name="Isolated">Lots isolés.</param>
/// <param name="FillPercent">Remplissage en pourcentage.</param>
/// <param name="Level">Normal, Warning ou Full.</param>
/// <param name="DeliveryState">clear, pending ou blocked.</param>
/// <param name="LastConfirmedAt">Dernier envoi confirmé.</param>
/// <param name="MissingSince">Plus ancien lot non confirmé.</param>
public sealed record OutboxView(int Pending, int Isolated, double FillPercent, string Level, string? DeliveryState, DateTimeOffset? LastConfirmedAt, DateTimeOffset? MissingSince);

/// <summary>État d'un travail.</summary>
/// <param name="Name">Nom.</param>
/// <param name="Outcome">Dernière issue.</param>
/// <param name="Detail">Dernier compte rendu.</param>
/// <param name="Warnings">Anomalies partielles.</param>
/// <param name="NextRunInSeconds">Délai avant la prochaine échéance.</param>
/// <param name="RunCount">Exécutions.</param>
/// <param name="IsOverdue">En dépassement.</param>
public sealed record JobView(string Name, string Outcome, string? Detail, IReadOnlyList<string> Warnings, int NextRunInSeconds, long RunCount, bool IsOverdue);

/// <summary>Contrôle de l'autodiagnostic.</summary>
/// <param name="Name">Contrôle.</param>
/// <param name="Succeeded">Réussi.</param>
/// <param name="Detail">Détail.</param>
public sealed record SelfCheckView(string Name, bool Succeeded, string Detail);

/// <summary>État complet du poste, lu par l'interface.</summary>
/// <param name="ServiceVersion">Version du service.</param>
/// <param name="StartedAt">Démarrage du service.</param>
/// <param name="StorageProblem">Problème de stockage bloquant, le cas échéant.</param>
/// <param name="Caller">Identité de l'appelant établie par le service.</param>
/// <param name="Installation">Installation courante.</param>
/// <param name="PendingEnrollment">Demande en attente.</param>
/// <param name="Policy">Politique en vigueur.</param>
/// <param name="Outbox">File d'envoi.</param>
/// <param name="Jobs">Travaux.</param>
/// <param name="SelfCheck">Autodiagnostic du démarrage.</param>
public sealed record AgentStatusView(
    string ServiceVersion,
    DateTimeOffset StartedAt,
    string? StorageProblem,
    CallerIdentity Caller,
    InstallationView? Installation,
    PendingEnrollmentView? PendingEnrollment,
    PolicyView Policy,
    OutboxView? Outbox,
    IReadOnlyList<JobView> Jobs,
    IReadOnlyList<SelfCheckView> SelfCheck);

/// <summary>Valeur retenue pour une minute.</summary>
/// <param name="Minute">Début de la minute (UTC).</param>
/// <param name="Value">Valeur.</param>
public sealed record MeasurementPointView(DateTimeOffset Minute, double Value);

/// <summary>Série de mesures récente.</summary>
/// <param name="Metric">Indicateur au format du contrat (cpu.usage, memory.used…).</param>
/// <param name="Component">Composant mesuré (system, C:, nom d'interface…).</param>
/// <param name="Unit">Unité (percent, bytes, bytesPerSecond, celsius).</param>
/// <param name="Quality">Qualité de la dernière observation (valid, unsupported, denied, error, disabled, stale, warming).</param>
/// <param name="Value">Dernière valeur, si elle est valide.</param>
/// <param name="MeasuredAt">Date de la dernière observation.</param>
/// <param name="History">Une valeur par minute sur les 60 dernières minutes.</param>
public sealed record MeasurementSeriesView(string Metric, string Component, string Unit, string Quality, double? Value, DateTimeOffset MeasuredAt, IReadOnlyList<MeasurementPointView> History);

/// <summary>Mesures récentes du poste.</summary>
/// <param name="CollectingSince">Première mesure retenue depuis le démarrage du service.</param>
/// <param name="Series">Séries.</param>
public sealed record MeasurementsView(DateTimeOffset? CollectingSince, IReadOnlyList<MeasurementSeriesView> Series);

/// <summary>Sérialisation du protocole local (générée à la compilation).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LocalRequest))]
[JsonSerializable(typeof(LocalResponse))]
[JsonSerializable(typeof(ServerCheckRequest))]
[JsonSerializable(typeof(EnrollmentStartRequest))]
[JsonSerializable(typeof(EnrollmentReply))]
[JsonSerializable(typeof(AgentStatusView))]
[JsonSerializable(typeof(MeasurementsView))]
public sealed partial class LocalChannelJson : JsonSerializerContext;
