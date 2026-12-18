using PcSentinel.Agent.Service;

var builder = Host.CreateApplicationBuilder(args);

// Exécution comme service Windows lorsque le processus est lancé par le gestionnaire de services.
builder.Services.AddWindowsService(options => options.ServiceName = "PcSentinelAgent");
builder.Services.AddHostedService<ServiceLifetimeLogger>();

var host = builder.Build();
await host.RunAsync();
