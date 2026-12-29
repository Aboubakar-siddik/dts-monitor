using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Service.Tests;

public sealed class PowerEventRelayTests
{
    [Fact]
    public async Task Sans_superviseur_rien_n_est_annonce_et_le_reveil_ne_demande_rien()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero));
        var relay = new PowerEventRelay(() => null, time, NullLogger.Instance);

        Assert.False(relay.Announce(PowerEventName.Suspend));
        Assert.False(relay.Announce(PowerEventName.Shutdown));

        var resumed = relay.ResumedAsync(TestContext.Current.CancellationToken);
        Assert.False(resumed.IsCompleted);
        time.Advance(PowerEventRelay.ResumeDelay);
        await resumed.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Les_delais_respectent_la_fenetre_laissee_par_Windows()
    {
        Assert.True(PowerEventRelay.AnnouncementTimeout <= TimeSpan.FromSeconds(5));
        Assert.True(PowerEventRelay.ResumeDelay >= TimeSpan.FromSeconds(1));
    }
}
