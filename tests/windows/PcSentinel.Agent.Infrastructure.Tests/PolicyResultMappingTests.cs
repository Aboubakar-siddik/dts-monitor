using System.Text.Json;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Agent.Infrastructure.Transport;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Infrastructure.Tests;

public sealed class PolicyResultMappingTests
{
    [Fact]
    public void Une_politique_appliquee_est_restituee_sans_code()
    {
        var decision = CollectionPolicy.LocalDefault.Evaluate(3, 30, 60, 24);

        var dto = AgentContractMapper.ToDto(decision);

        Assert.Equal(3, dto.Revision);
        Assert.Equal(PolicyApplicationStatus.Applied, dto.Status);
        Assert.Null(dto.Code);
    }

    [Fact]
    public void Un_refus_porte_son_code_dans_le_json_du_contrat()
    {
        var decision = CollectionPolicy.LocalDefault.Evaluate(4, 30, 10, 24);

        var json = JsonSerializer.Serialize(AgentContractMapper.ToDto(decision), AgentJsonContext.Default.ApplicationResultDto);

        Assert.Equal("""{"revision":4,"status":"rejected","code":"INTERVAL_OUT_OF_BOUNDS"}""", json);
    }

    [Fact]
    public void Une_decision_sans_revision_valide_n_est_pas_transmise()
    {
        var decision = CollectionPolicy.LocalDefault.Evaluate(0, 30, 60, 24);

        Assert.Throws<ArgumentException>(() => AgentContractMapper.ToDto(decision));
    }
}
