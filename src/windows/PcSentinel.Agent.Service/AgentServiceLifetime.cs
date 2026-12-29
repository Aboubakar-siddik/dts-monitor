using System.ServiceProcess;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Options;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Service;

/// <summary>
/// Cycle de vie du service Windows complété des événements d'alimentation : annonce de la veille
/// (<c>PBT_APMSUSPEND</c>) et de l'arrêt du système (<c>SERVICE_CONTROL_SHUTDOWN</c>), signe de vie au réveil. Un arrêt
/// du service par l'utilisateur ou par l'installateur n'est pas annoncé : le poste reste allumé.
/// </summary>
internal sealed class AgentServiceLifetime : WindowsServiceLifetime
{
    private readonly PowerEventRelay _relay;
    private readonly IHostApplicationLifetime _applicationLifetime;

    public AgentServiceLifetime(
        IHostEnvironment environment,
        IHostApplicationLifetime applicationLifetime,
        ILoggerFactory loggerFactory,
        IOptions<HostOptions> hostOptions,
        IOptions<WindowsServiceLifetimeOptions> serviceOptions,
        AgentRuntimeHolder holder,
        TimeProvider timeProvider)
        : base(environment, applicationLifetime, loggerFactory, hostOptions, serviceOptions)
    {
        _applicationLifetime = applicationLifetime;
        _relay = new PowerEventRelay(() => holder.Runtime?.Supervisor, timeProvider, loggerFactory.CreateLogger("Alimentation"));
        CanHandlePowerEvent = true;
        CanShutdown = true;
    }

    /// <inheritdoc />
    protected override bool OnPowerEvent(PowerBroadcastStatus powerStatus)
    {
        switch (powerStatus)
        {
            case PowerBroadcastStatus.Suspend:
                _relay.Announce(PowerEventName.Suspend);
                break;
            case PowerBroadcastStatus.ResumeSuspend:
            case PowerBroadcastStatus.ResumeAutomatic:
                _ = _relay.ResumedAsync(_applicationLifetime.ApplicationStopping);
                break;
        }

        return base.OnPowerEvent(powerStatus);
    }

    /// <inheritdoc />
    protected override void OnShutdown()
    {
        _relay.Announce(PowerEventName.Shutdown);
        base.OnShutdown();
    }
}
