using System.Text.Json.Serialization;
using DtsMonitor.Contracts.Serialization;

namespace DtsMonitor.Contracts.Agent;

/// <summary>
/// Sérialisation JSON générée à la compilation pour les échanges de l'agent : noms en camelCase,
/// énumérations sous forme de texte, propriétés nulles omises, dates UTC terminées par « Z ».
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    AllowOutOfOrderMetadataProperties = true,
    RespectNullableAnnotations = true,
    Converters = [typeof(UtcDateTimeOffsetJsonConverter)])]
[JsonSerializable(typeof(EnrollmentRequestDto))]
[JsonSerializable(typeof(ResumeRequestDto))]
[JsonSerializable(typeof(EnrollmentDto))]
[JsonSerializable(typeof(ChallengeRequestDto))]
[JsonSerializable(typeof(ChallengeDto))]
[JsonSerializable(typeof(RenewalRequestDto))]
[JsonSerializable(typeof(RenewedCertificateDto))]
[JsonSerializable(typeof(HeartbeatDto))]
[JsonSerializable(typeof(ContactDto))]
[JsonSerializable(typeof(CollectionPolicyDto))]
[JsonSerializable(typeof(ApplicationResultDto))]
[JsonSerializable(typeof(ReceiptDto))]
[JsonSerializable(typeof(BatchRequestDto))]
[JsonSerializable(typeof(LocalBatchDto))]
[JsonSerializable(typeof(BatchResultDto))]
[JsonSerializable(typeof(ProblemDto))]
public sealed partial class AgentJsonContext : JsonSerializerContext;
