using PcSentinel.Agent.Domain.Batches;
using PcSentinel.Agent.Domain.Delivery;
using PcSentinel.Agent.Domain.Observations;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Infrastructure.Transport;

/// <summary>Conversion entre le domaine de l'agent et les modèles d'échange du contrat.</summary>
public static class AgentContractMapper
{
    /// <summary>Convertit une observation du domaine.</summary>
    /// <param name="observation">Observation à convertir.</param>
    /// <returns>Modèle d'échange ; la valeur n'est renseignée que pour une mesure valide.</returns>
    public static ObservationDto ToDto(Observation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        return new ObservationDto
        {
            Metric = ToContract(observation.Metric),
            Component = observation.Component,
            MeasuredAt = observation.MeasuredAt,
            Unit = ToContract(observation.Unit),
            Quality = ToContract(observation.Quality),
            Value = observation.Value,
        };
    }

    /// <summary>Convertit un lot de mesures du domaine.</summary>
    /// <param name="batch">Lot à convertir.</param>
    /// <returns>Lot au format du contrat.</returns>
    public static LocalBatchDto ToDto(MeasurementBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return new LocalBatchDto
        {
            Id = batch.Id.Value,
            Sequence = batch.Sequence,
            Payload = new MeasurementsPayloadDto { Observations = batch.Observations.Select(ToDto).ToArray() },
        };
    }

    /// <summary>Prépare une enveloppe d'envoi.</summary>
    /// <param name="batches">Entre 1 et 50 lots d'identifiants distincts.</param>
    /// <returns>Enveloppe au format du contrat.</returns>
    public static BatchRequestDto ToRequest(IReadOnlyCollection<MeasurementBatch> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);
        if (batches.Count is 0 or > BatchRequestDto.MaxBatches)
        {
            throw new ArgumentException($"Une enveloppe contient entre 1 et {BatchRequestDto.MaxBatches} lots.", nameof(batches));
        }

        if (batches.Select(batch => batch.Id).Distinct().Count() != batches.Count)
        {
            throw new ArgumentException("Une enveloppe ne peut pas contenir deux fois le même lot.", nameof(batches));
        }

        return new BatchRequestDto { Batches = batches.Select(ToDto).ToArray() };
    }

    /// <summary>
    /// Interprète les résultats du serveur pour les lots envoyés. Par prudence, tout résultat absent, dupliqué
    /// ou non conforme au contrat est traité comme une absence de résultat : le lot reste en file et sera renvoyé,
    /// il n'est ni retiré ni isolé.
    /// </summary>
    /// <param name="result">Réponse du serveur.</param>
    /// <param name="sentBatchIds">Identifiants des lots envoyés.</param>
    /// <returns>Résultat par lot et écarts constatés.</returns>
    public static BatchResultInterpretation Interpret(BatchResultDto result, IReadOnlyCollection<BatchId> sentBatchIds)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(sentBatchIds);
        var anomalies = new List<string>();
        var byId = result.Results.GroupBy(item => item.Id).ToDictionary(group => group.Key, group => group.ToArray());
        var outcomes = new Dictionary<BatchId, DeliveryOutcome>();

        foreach (var batchId in sentBatchIds)
        {
            if (!byId.TryGetValue(batchId.Value, out var matches))
            {
                anomalies.Add($"Aucun résultat pour le lot {batchId}.");
                outcomes[batchId] = DeliveryOutcome.NoResult();
            }
            else if (matches.Length > 1)
            {
                anomalies.Add($"Plusieurs résultats pour le lot {batchId}.");
                outcomes[batchId] = DeliveryOutcome.NoResult();
            }
            else
            {
                outcomes[batchId] = ToOutcome(batchId, matches[0], anomalies);
            }
        }

        var sent = sentBatchIds.Select(id => id.Value).ToHashSet();
        foreach (var unknown in byId.Keys.Where(id => !sent.Contains(id)))
        {
            anomalies.Add($"Résultat reçu pour un lot non envoyé : {unknown}.");
        }

        return new BatchResultInterpretation(outcomes, anomalies);
    }

    private static DeliveryOutcome ToOutcome(BatchId batchId, DeliveryResultDto item, List<string> anomalies)
    {
        var code = string.IsNullOrWhiteSpace(item.Code) ? null : item.Code.Trim();
        var codeIsValid = code is { Length: <= DeliveryOutcome.MaxCodeLength };
        switch (item.Status)
        {
            case DeliveryStatus.Accepted:
                return DeliveryOutcome.Accepted();
            case DeliveryStatus.Duplicate:
                return DeliveryOutcome.Duplicate();
            case DeliveryStatus.Retry when codeIsValid:
                TimeSpan? delay = null;
                if (item.RetryAfterSeconds is { } seconds)
                {
                    if (seconds is >= 1 and <= 86_400)
                    {
                        delay = TimeSpan.FromSeconds(seconds);
                    }
                    else
                    {
                        anomalies.Add($"Délai de nouvel envoi hors bornes pour le lot {batchId} : ignoré.");
                    }
                }

                return DeliveryOutcome.Retry(code!, delay);
            case DeliveryStatus.Rejected when codeIsValid:
                return DeliveryOutcome.Rejected(code!);
            case DeliveryStatus.Conflict when codeIsValid:
                return DeliveryOutcome.Conflict(code!);
            default:
                anomalies.Add($"Résultat « {item.Status} » sans code valide pour le lot {batchId} : lot conservé.");
                return DeliveryOutcome.NoResult();
        }
    }

    private static MetricName ToContract(Metric metric) => metric switch
    {
        Metric.CpuUsage => MetricName.CpuUsage,
        Metric.MemoryUsed => MetricName.MemoryUsed,
        Metric.MemoryAvailable => MetricName.MemoryAvailable,
        Metric.VolumeFree => MetricName.VolumeFree,
        Metric.NetworkReceived => MetricName.NetworkReceived,
        Metric.NetworkSent => MetricName.NetworkSent,
        Metric.GpuUsage => MetricName.GpuUsage,
        Metric.Temperature => MetricName.Temperature,
        _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, "Indicateur sans correspondance dans le contrat."),
    };

    private static UnitName ToContract(MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Percent => UnitName.Percent,
        MeasurementUnit.Bytes => UnitName.Bytes,
        MeasurementUnit.BytesPerSecond => UnitName.BytesPerSecond,
        MeasurementUnit.Celsius => UnitName.Celsius,
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unité sans correspondance dans le contrat."),
    };

    private static QualityName ToContract(ObservationQuality quality) => quality switch
    {
        ObservationQuality.Valid => QualityName.Valid,
        ObservationQuality.Unsupported => QualityName.Unsupported,
        ObservationQuality.Denied => QualityName.Denied,
        ObservationQuality.Error => QualityName.Error,
        ObservationQuality.Disabled => QualityName.Disabled,
        ObservationQuality.Stale => QualityName.Stale,
        ObservationQuality.Warming => QualityName.Warming,
        _ => throw new ArgumentOutOfRangeException(nameof(quality), quality, "Qualité sans correspondance dans le contrat."),
    };
}
