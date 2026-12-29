using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.EventLog;
using PcSentinel.Agent.Service;

var builder = Host.CreateApplicationBuilder(args);

// Exécution comme service Windows lorsque le processus est lancé par le gestionnaire de services ;
// lancé depuis une console, le service fonctionne au premier plan (développement).
builder.Services.AddWindowsService(options => options.ServiceName = AgentOptions.ServiceName);
if (WindowsServiceHelpers.IsWindowsService())
{
    // Annonce de la veille et de l'arrêt du poste au serveur local (ADR 0014, P2).
    builder.Services.AddSingleton<IHostLifetime, AgentServiceLifetime>();
}

builder.Services.Configure<EventLogSettings>(settings =>
{
    settings.SourceName = AgentOptions.EventSource;
    settings.LogName = "Application";
});
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(25));
builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection("Agent"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AgentRuntimeHolder>();
builder.Services.AddHostedService<LocalChannelHost>();
builder.Services.AddHostedService<AgentWorker>();

var host = builder.Build();
await host.RunAsync();
