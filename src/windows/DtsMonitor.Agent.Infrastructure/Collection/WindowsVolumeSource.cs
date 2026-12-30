using DtsMonitor.Agent.Application.Collection;
using DtsMonitor.Agent.Domain.Observations;

namespace DtsMonitor.Agent.Infrastructure.Collection;

/// <summary>Volumes locaux fixes. Les lecteurs amovibles, réseau et optiques ne sont pas mesurés.</summary>
public sealed class WindowsVolumeSource : IVolumeSource
{
    /// <inheritdoc />
    public IReadOnlyList<VolumeReading> ReadFixedVolumes()
    {
        var readings = new List<VolumeReading>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed)
            {
                continue;
            }

            var name = drive.Name.TrimEnd('\\');
            try
            {
                readings.Add(drive.IsReady
                    ? new VolumeReading(name, drive.TotalSize, drive.TotalFreeSpace, ObservationQuality.Valid)
                    : new VolumeReading(name, null, null, ObservationQuality.Stale));
            }
            catch (UnauthorizedAccessException)
            {
                readings.Add(new VolumeReading(name, null, null, ObservationQuality.Denied));
            }
            catch (IOException)
            {
                readings.Add(new VolumeReading(name, null, null, ObservationQuality.Error));
            }
        }

        return readings;
    }
}
