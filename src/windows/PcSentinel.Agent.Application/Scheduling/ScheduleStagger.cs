using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PcSentinel.Agent.Application.Scheduling;

/// <summary>
/// Calcule le décalage initial d'un travail. Il est pseudo-aléatoire mais stable pour une installation donnée :
/// les postes d'un parc ne collectent pas tous au même instant, et un même poste garde son rythme d'un
/// redémarrage à l'autre.
/// </summary>
public static class ScheduleStagger
{
    /// <summary>Décalage initial maximal, quel que soit l'intervalle.</summary>
    public static readonly TimeSpan MaxInitialDelay = TimeSpan.FromMinutes(5);

    /// <summary>Calcule le décalage initial.</summary>
    /// <param name="seed">Graine propre à l'installation.</param>
    /// <param name="jobName">Nom du travail.</param>
    /// <param name="interval">Intervalle du travail.</param>
    /// <returns>Décalage dans [0, min(intervalle, <see cref="MaxInitialDelay"/>)).</returns>
    public static TimeSpan InitialDelay(Guid seed, string jobName, TimeSpan interval)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobName);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);

        var nameBytes = Encoding.UTF8.GetBytes(jobName);
        var input = new byte[16 + nameBytes.Length];
        seed.TryWriteBytes(input);
        nameBytes.CopyTo(input, 16);
        var hash = SHA256.HashData(input);
        var fraction = (BinaryPrimitives.ReadUInt64LittleEndian(hash) >> 11) / (double)(1UL << 53);

        var window = interval < MaxInitialDelay ? interval : MaxInitialDelay;
        return TimeSpan.FromTicks((long)(window.Ticks * fraction));
    }
}
