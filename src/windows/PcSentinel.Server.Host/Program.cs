using Microsoft.Extensions.Logging.EventLog;
using PcSentinel.Server.Common;
using PcSentinel.Server.Host;

var builder = Host.CreateApplicationBuilder(args);

// Service Windows lancé par le gestionnaire de services ; depuis une console, fonctionne au premier plan.
builder.Services.AddWindowsService(options => options.ServiceName = EdgeServiceInfo.ServiceName);
builder.Services.Configure<EventLogSettings>(settings =>
{
    settings.SourceName = EdgeServiceInfo.EventSource;
    settings.LogName = "Application";
});

// Le serveur dispose de 15 s pour s'arrêter proprement : le délai d'arrêt du service les englobe.
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(25));
builder.Services.Configure<EdgeHostOptions>(builder.Configuration.GetSection("EdgeHost"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<EdgeHostWorker>();

var host = builder.Build();
await host.RunAsync();
