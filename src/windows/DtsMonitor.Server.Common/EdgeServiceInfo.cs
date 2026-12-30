namespace DtsMonitor.Server.Common;

/// <summary>Identité du service Windows du serveur local (ADR 0012, G3).</summary>
public static class EdgeServiceInfo
{
    /// <summary>Nom du service.</summary>
    public const string ServiceName = "DtsMonitorEdge";

    /// <summary>Nom affiché du service.</summary>
    public const string DisplayName = "DTS Monitor Serveur local";

    /// <summary>Source du journal des événements Windows.</summary>
    public const string EventSource = "DTS Monitor Serveur";

    /// <summary>Port par défaut des agents.</summary>
    public const int DefaultAgentPort = 8443;

    /// <summary>Port par défaut de l'administration locale.</summary>
    public const int DefaultAdminPort = 8444;
}
