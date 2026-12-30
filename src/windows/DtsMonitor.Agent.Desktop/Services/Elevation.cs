using System.ComponentModel;
using System.Diagnostics;

namespace DtsMonitor.Agent.Desktop.Services;

/// <summary>Relance de l'interface avec les droits administrateur (confirmation Windows).</summary>
internal interface IElevation
{
    /// <summary>Relance l'application élevée.</summary>
    /// <param name="arguments">Arguments de la nouvelle instance.</param>
    /// <returns><see langword="true"/> si l'utilisateur a accepté.</returns>
    bool RelaunchElevated(string arguments);
}

/// <summary>Relance par le verbe « runas » de Windows.</summary>
internal sealed class WindowsElevation : IElevation
{
    public bool RelaunchElevated(string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = arguments,
            });
            return process is not null;
        }
        catch (Win32Exception)
        {
            // Confirmation refusée par l'utilisateur.
            return false;
        }
    }
}
