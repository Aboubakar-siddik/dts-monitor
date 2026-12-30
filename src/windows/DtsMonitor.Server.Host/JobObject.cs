using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DtsMonitor.Server.Host;

/// <summary>
/// Objet de travail Windows « tuer à la fermeture » : tout processus qui y est placé, et ses descendants, s'arrête
/// quand le service hôte se termine, même brutalement (aucun node.exe orphelin, G3).
/// </summary>
internal sealed partial class JobObject : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;

    private readonly SafeJobHandle _handle;

    private JobObject(SafeJobHandle handle)
    {
        _handle = handle;
    }

    /// <summary>Crée l'objet de travail.</summary>
    /// <returns>Objet de travail.</returns>
    public static JobObject Create()
    {
        var handle = CreateJobObjectW(0, null);
        if (handle.IsInvalid)
        {
            throw new InvalidOperationException($"Création de l'objet de travail impossible (erreur {Marshal.GetLastPInvokeError()}).");
        }

        var limits = new ExtendedLimitInformation { BasicLimitInformation = new BasicLimitInformation { LimitFlags = KillOnJobClose } };
        if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimitInformation>()))
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new InvalidOperationException($"Configuration de l'objet de travail impossible (erreur {error}).");
        }

        return new JobObject(handle);
    }

    /// <summary>Place un processus dans l'objet de travail.</summary>
    /// <param name="process">Processus démarré.</param>
    /// <returns><see langword="false"/> si le processus s'est déjà terminé.</returns>
    public bool Assign(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (AssignProcessToJobObject(_handle, process.SafeHandle))
        {
            return true;
        }

        return process.HasExited
            ? false
            : throw new InvalidOperationException($"Processus non rattaché à l'objet de travail (erreur {Marshal.GetLastPInvokeError()}).");
    }

    /// <inheritdoc />
    public void Dispose() => _handle.Dispose();

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeJobHandle CreateJobObjectW(nint attributes, string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(SafeJobHandle job, int infoClass, ref ExtendedLimitInformation info, uint length);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeJobHandle job, SafeProcessHandle process);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    /// <summary>Descripteur d'objet de travail.</summary>
    internal sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        /// <summary>Crée un descripteur vide (utilisé par l'interopérabilité).</summary>
        public SafeJobHandle()
            : base(ownsHandle: true)
        {
        }

        /// <inheritdoc />
        protected override bool ReleaseHandle() => CloseHandle(handle);
    }
}
