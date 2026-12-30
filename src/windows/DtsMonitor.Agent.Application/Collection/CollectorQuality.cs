using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Application.Collection;

/// <summary>Conversion des erreurs de lecture en qualité d'observation.</summary>
internal static class CollectorQuality
{
    public static ObservationQuality FromException(Exception exception) =>
        exception is UnauthorizedAccessException ? ObservationQuality.Denied : ObservationQuality.Error;

    public static string Component(string name)
    {
        var trimmed = string.IsNullOrWhiteSpace(name) ? "inconnu" : name.Trim();
        return trimmed.Length <= Observation.MaxComponentLength ? trimmed : trimmed[..Observation.MaxComponentLength];
    }
}
