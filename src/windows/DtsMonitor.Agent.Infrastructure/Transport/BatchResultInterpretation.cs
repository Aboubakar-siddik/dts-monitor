using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Delivery;

namespace DtsMonitor.Agent.Infrastructure.Transport;

/// <summary>
/// Résultat interprété d'un envoi : un résultat de domaine par lot envoyé, et la liste des écarts
/// constatés par rapport au contrat (résultat absent, dupliqué, inconnu ou mal formé).
/// </summary>
/// <param name="Outcomes">Résultat retenu pour chaque lot envoyé.</param>
/// <param name="Anomalies">Écarts constatés, à journaliser.</param>
public sealed record BatchResultInterpretation(
    IReadOnlyDictionary<BatchId, DeliveryOutcome> Outcomes,
    IReadOnlyList<string> Anomalies);
