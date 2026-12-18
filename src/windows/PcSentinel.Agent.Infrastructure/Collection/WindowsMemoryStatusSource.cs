using System.ComponentModel;
using System.Runtime.InteropServices;
using PcSentinel.Agent.Application.Collection;

namespace PcSentinel.Agent.Infrastructure.Collection;

/// <summary>Mémoire physique lue par GlobalMemoryStatusEx.</summary>
public sealed class WindowsMemoryStatusSource : IMemoryStatusSource
{
    /// <inheritdoc />
    public MemoryStatus Read()
    {
        var status = new NativeMethods.MemoryStatusEx { Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatusEx>() };
        if (!NativeMethods.GlobalMemoryStatusEx(ref status))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return new MemoryStatus(status.TotalPhysical, status.AvailablePhysical);
    }
}
