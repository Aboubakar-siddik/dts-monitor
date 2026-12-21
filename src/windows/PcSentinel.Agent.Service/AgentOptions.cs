using System.Reflection;

namespace PcSentinel.Agent.Service;

/// <summary>Configuration du service (section <c>Agent</c> de appsettings.json).</summary>
internal sealed class AgentOptions
{
    /// <summary>Nom du service Windows.</summary>
    public const string ServiceName = "PcSentinelAgent";

    /// <summary>Source du journal d'événements Windows (créée par le script d'installation).</summary>
    public const string EventSource = "PcSentinel Agent";

    /// <summary>Dossier des données ; par défaut <c>%ProgramData%\PcSentinel\Agent</c>.</summary>
    public string? DataDirectory { get; set; }

    /// <summary>Version de l'agent (1 à 30 caractères), issue de l'assemblage.</summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var informational = typeof(AgentOptions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var version = informational.Split('+')[0];
        return version.Length <= 30 ? version : version[..30];
    }
}
