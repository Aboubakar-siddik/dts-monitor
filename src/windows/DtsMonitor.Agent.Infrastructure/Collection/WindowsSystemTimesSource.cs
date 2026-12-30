using System.ComponentModel;
using System.Runtime.InteropServices;
using DtsMonitor.Agent.Application.Collection;

namespace DtsMonitor.Agent.Infrastructure.Collection;

/// <summary>Temps processeur cumulés lus par GetSystemTimes.</summary>
public sealed class WindowsSystemTimesSource : ISystemTimesSource
{
    /// <inheritdoc />
    public CpuTimesSample Read()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return new CpuTimesSample(idle, kernel, user);
    }
}
