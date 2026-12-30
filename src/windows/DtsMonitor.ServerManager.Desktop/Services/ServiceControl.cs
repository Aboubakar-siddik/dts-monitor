using System.ComponentModel;
using System.ServiceProcess;
using DtsMonitor.Server.Common;

namespace DtsMonitor.ServerManager.Desktop.Services;

/// <summary>État du service Windows du serveur.</summary>
internal enum ServiceState
{
    NotInstalled,
    Stopped,
    Starting,
    Running,
    Stopping,
}

/// <summary>Pilotage du service Windows du serveur local.</summary>
internal interface IServiceControl
{
    ServiceState GetState();

    Task StartAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}

/// <summary>Erreur de pilotage du service, avec un message lisible.</summary>
/// <param name="message">Message.</param>
/// <param name="inner">Cause.</param>
internal sealed class ServiceControlException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Implémentation par le Gestionnaire de services Windows.</summary>
internal sealed class WindowsServiceControl : IServiceControl
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(40);

    public ServiceState GetState()
    {
        try
        {
            using var service = new ServiceController(EdgeServiceInfo.ServiceName);
            return service.Status switch
            {
                ServiceControllerStatus.Running => ServiceState.Running,
                ServiceControllerStatus.StartPending or ServiceControllerStatus.ContinuePending => ServiceState.Starting,
                ServiceControllerStatus.StopPending or ServiceControllerStatus.PausePending => ServiceState.Stopping,
                _ => ServiceState.Stopped,
            };
        }
        catch (InvalidOperationException)
        {
            return ServiceState.NotInstalled;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.Run(
        () => Change(service =>
        {
            if (service.Status != ServiceControllerStatus.Running)
            {
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, Timeout);
            }
        }),
        cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.Run(
        () => Change(service =>
        {
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, Timeout);
            }
        }),
        cancellationToken);

    private static void Change(Action<ServiceController> action)
    {
        try
        {
            using var service = new ServiceController(EdgeServiceInfo.ServiceName);
            action(service);
        }
        catch (InvalidOperationException exception) when (exception.InnerException is Win32Exception { NativeErrorCode: 5 })
        {
            throw new ServiceControlException("Accès refusé : ouvrez le gestionnaire en administrateur.", exception);
        }
        catch (InvalidOperationException exception)
        {
            throw new ServiceControlException($"Le service {EdgeServiceInfo.ServiceName} n'a pas pu changer d'état : {exception.Message}", exception);
        }
        catch (System.ServiceProcess.TimeoutException exception)
        {
            throw new ServiceControlException("Le service n'a pas répondu à temps ; consultez le journal.", exception);
        }
    }
}
