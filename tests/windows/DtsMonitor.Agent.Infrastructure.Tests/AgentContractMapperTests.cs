using System.Text.Json;
using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Delivery;
using DtsMonitor.Agent.Domain.Observations;
using DtsMonitor.Agent.Infrastructure.Transport;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Infrastructure.Tests;

public sealed class AgentContractMapperTests
{
    private static readonly DateTimeOffset Moment = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private static MeasurementBatch Batch(long sequence = 41) => new(
        BatchId.New(),
        sequence,
        Moment,
        [
            Observation.Valid(Metric.CpuUsage, "system", Moment, 0),
            Observation.Unavailable(Metric.Temperature, "cpu0", Moment, ObservationQuality.Unsupported),
        ]);

    [Fact]
    public void Une_mesure_valide_conserve_sa_valeur_meme_nulle()
    {
        var dto = AgentContractMapper.ToDto(Observation.Valid(Metric.CpuUsage, "system", Moment, 0));

        Assert.Equal(QualityName.Valid, dto.Quality);
        Assert.Equal(0, dto.Value);
        Assert.Equal(UnitName.Percent, dto.Unit);
    }

    [Fact]
    public void Une_mesure_indisponible_est_transmise_sans_valeur()
    {
        var batch = Batch();

        var json = JsonSerializer.Serialize(AgentContractMapper.ToRequest([batch]), AgentJsonContext.Default.BatchRequestDto);

        using var document = JsonDocument.Parse(json);
        var observations = document.RootElement.GetProperty("batches")[0].GetProperty("payload").GetProperty("observations");
        Assert.True(observations[0].TryGetProperty("value", out _));
        Assert.False(observations[1].TryGetProperty("value", out _));
        Assert.Equal("unsupported", observations[1].GetProperty("quality").GetString());
    }

    [Fact]
    public void Le_lot_est_serialise_selon_le_contrat()
    {
        var batch = Batch(41);

        var json = JsonSerializer.Serialize(AgentContractMapper.ToRequest([batch]), AgentJsonContext.Default.BatchRequestDto);

        Assert.Contains("\"sequence\":\"41\"", json, StringComparison.Ordinal);
        Assert.Contains("\"schemaVersion\":1", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"measurements\"", json, StringComparison.Ordinal);
        Assert.Contains("\"metric\":\"cpu.usage\"", json, StringComparison.Ordinal);
        Assert.Contains("\"measuredAt\":\"2026-12-18T08:00:00Z\"", json, StringComparison.Ordinal);
        Assert.Contains($"\"id\":\"{batch.Id}\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Chaque_indicateur_du_domaine_a_une_correspondance_et_une_unite_coherente()
    {
        foreach (var metric in Enum.GetValues<Metric>())
        {
            var observation = Observation.Unavailable(metric, "composant", Moment, ObservationQuality.Unsupported);

            var dto = AgentContractMapper.ToDto(observation);

            Assert.Equal(observation.Unit.ToString(), dto.Unit.ToString());
        }
    }

    [Fact]
    public void Chaque_qualite_du_domaine_a_une_correspondance()
    {
        foreach (var quality in Enum.GetValues<ObservationQuality>().Where(item => item != ObservationQuality.Valid))
        {
            var dto = AgentContractMapper.ToDto(Observation.Unavailable(Metric.CpuUsage, "system", Moment, quality));

            Assert.Equal(quality.ToString(), dto.Quality.ToString());
        }
    }

    [Fact]
    public void Une_enveloppe_vide_ou_trop_volumineuse_est_refusee()
    {
        Assert.Throws<ArgumentException>(() => AgentContractMapper.ToRequest([]));
        var tooMany = Enumerable.Range(1, BatchRequestDto.MaxBatches + 1).Select(i => Batch(i)).ToArray();
        Assert.Throws<ArgumentException>(() => AgentContractMapper.ToRequest(tooMany));
    }

    [Fact]
    public void Une_enveloppe_ne_peut_pas_contenir_deux_fois_le_meme_lot()
    {
        var batch = Batch();

        Assert.Throws<ArgumentException>(() => AgentContractMapper.ToRequest([batch, batch]));
    }

    [Fact]
    public void Les_resultats_du_serveur_sont_appliques_lot_par_lot()
    {
        var accepted = BatchId.New();
        var duplicate = BatchId.New();
        var retry = BatchId.New();
        var rejected = BatchId.New();
        var response = Response(
            new DeliveryResultDto { Id = accepted.Value, Status = DeliveryStatus.Accepted },
            new DeliveryResultDto { Id = duplicate.Value, Status = DeliveryStatus.Duplicate },
            new DeliveryResultDto { Id = retry.Value, Status = DeliveryStatus.Retry, Code = "STORAGE_BUSY", RetryAfterSeconds = 60 },
            new DeliveryResultDto { Id = rejected.Value, Status = DeliveryStatus.Rejected, Code = "SCHEMA_VERSION" });

        var interpretation = AgentContractMapper.Interpret(response, [accepted, duplicate, retry, rejected]);

        Assert.Empty(interpretation.Anomalies);
        Assert.Equal(DeliveryOutcomeKind.Accepted, interpretation.Outcomes[accepted].Kind);
        Assert.Equal(DeliveryOutcomeKind.Duplicate, interpretation.Outcomes[duplicate].Kind);
        Assert.Equal(TimeSpan.FromSeconds(60), interpretation.Outcomes[retry].RetryAfter);
        Assert.Equal("SCHEMA_VERSION", interpretation.Outcomes[rejected].Code);
    }

    [Fact]
    public void Un_lot_sans_resultat_reste_en_file()
    {
        var answered = BatchId.New();
        var forgotten = BatchId.New();

        var interpretation = AgentContractMapper.Interpret(
            Response(new DeliveryResultDto { Id = answered.Value, Status = DeliveryStatus.Accepted }),
            [answered, forgotten]);

        Assert.Equal(DeliveryOutcomeKind.NoResult, interpretation.Outcomes[forgotten].Kind);
        Assert.Single(interpretation.Anomalies);
    }

    [Fact]
    public void Des_resultats_contradictoires_pour_un_meme_lot_le_gardent_en_file()
    {
        var id = BatchId.New();

        var interpretation = AgentContractMapper.Interpret(
            Response(
                new DeliveryResultDto { Id = id.Value, Status = DeliveryStatus.Accepted },
                new DeliveryResultDto { Id = id.Value, Status = DeliveryStatus.Rejected, Code = "X" }),
            [id]);

        Assert.Equal(DeliveryOutcomeKind.NoResult, interpretation.Outcomes[id].Kind);
    }

    [Theory]
    [InlineData(DeliveryStatus.Rejected)]
    [InlineData(DeliveryStatus.Conflict)]
    [InlineData(DeliveryStatus.Retry)]
    public void Un_resultat_negatif_sans_code_n_isole_pas_le_lot(DeliveryStatus status)
    {
        var id = BatchId.New();

        var interpretation = AgentContractMapper.Interpret(Response(new DeliveryResultDto { Id = id.Value, Status = status }), [id]);

        Assert.Equal(DeliveryOutcomeKind.NoResult, interpretation.Outcomes[id].Kind);
        Assert.Single(interpretation.Anomalies);
    }

    [Fact]
    public void Un_delai_hors_bornes_est_ignore_et_signale()
    {
        var id = BatchId.New();

        var interpretation = AgentContractMapper.Interpret(
            Response(new DeliveryResultDto { Id = id.Value, Status = DeliveryStatus.Retry, Code = "BUSY", RetryAfterSeconds = 999_999 }),
            [id]);

        Assert.Equal(DeliveryOutcomeKind.Retry, interpretation.Outcomes[id].Kind);
        Assert.Null(interpretation.Outcomes[id].RetryAfter);
        Assert.Single(interpretation.Anomalies);
    }

    [Fact]
    public void Un_resultat_pour_un_lot_non_envoye_est_signale_sans_effet()
    {
        var sent = BatchId.New();

        var interpretation = AgentContractMapper.Interpret(
            Response(
                new DeliveryResultDto { Id = sent.Value, Status = DeliveryStatus.Accepted },
                new DeliveryResultDto { Id = Guid.NewGuid(), Status = DeliveryStatus.Accepted }),
            [sent]);

        Assert.Single(interpretation.Outcomes);
        Assert.Single(interpretation.Anomalies);
    }

    private static BatchResultDto Response(params DeliveryResultDto[] results) => new() { ReceivedAt = Moment, Results = results };
}
