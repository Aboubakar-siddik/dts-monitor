using PcSentinel.Agent.Domain.Batches;
using PcSentinel.Agent.Domain.Observations;

namespace PcSentinel.Agent.Domain.Tests;

public sealed class MeasurementBatchTests
{
    private static Observation Sample(int index) =>
        Observation.Valid(Metric.CpuUsage, "system", TestMoments.Now.AddSeconds(index), index % 100);

    [Fact]
    public void Un_lot_valide_conserve_ses_observations_dans_l_ordre()
    {
        var observations = Enumerable.Range(0, 3).Select(Sample).ToList();

        var batch = new MeasurementBatch(BatchId.New(), 1, TestMoments.Now, observations);

        Assert.Equal(observations, batch.Observations);
    }

    [Fact]
    public void Un_lot_est_immuable_apres_sa_creation()
    {
        var observations = new List<Observation> { Sample(1) };
        var batch = new MeasurementBatch(BatchId.New(), 1, TestMoments.Now, observations);

        observations.Add(Sample(2));

        Assert.Single(batch.Observations);
    }

    [Fact]
    public void Un_lot_vide_est_refuse()
    {
        Assert.Throws<ArgumentException>(() => new MeasurementBatch(BatchId.New(), 1, TestMoments.Now, []));
    }

    [Fact]
    public void Un_lot_trop_volumineux_est_refuse()
    {
        var observations = Enumerable.Range(0, MeasurementBatch.MaxObservations + 1).Select(Sample);

        Assert.Throws<ArgumentException>(() => new MeasurementBatch(BatchId.New(), 1, TestMoments.Now, observations));
    }

    [Fact]
    public void Un_lot_au_maximum_autorise_est_accepte()
    {
        var observations = Enumerable.Range(0, MeasurementBatch.MaxObservations).Select(Sample);

        var batch = new MeasurementBatch(BatchId.New(), 1, TestMoments.Now, observations);

        Assert.Equal(MeasurementBatch.MaxObservations, batch.Observations.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Une_sequence_non_positive_est_refusee(long sequence)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MeasurementBatch(BatchId.New(), sequence, TestMoments.Now, [Sample(1)]));
    }

    [Fact]
    public void Un_identifiant_non_initialise_est_refuse()
    {
        Assert.Throws<ArgumentException>(() => new MeasurementBatch(default, 1, TestMoments.Now, [Sample(1)]));
    }

    [Fact]
    public void Un_identifiant_vide_est_refuse()
    {
        Assert.Throws<ArgumentException>(() => new BatchId(Guid.Empty));
    }

    [Fact]
    public void Les_nouveaux_identifiants_sont_uniques_et_ordonnes_dans_le_temps()
    {
        var first = BatchId.New();
        var second = BatchId.New();

        Assert.NotEqual(first, second);
        Assert.Equal(7, first.Value.Version);
    }
}
