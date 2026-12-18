using System.Runtime.InteropServices;

namespace PcSentinel.Agent.Infrastructure.Collection;

/// <summary>Appels natifs Windows utilisés par les collecteurs (documentés comme accessibles sans droits d'administration).</summary>
internal static partial class NativeMethods
{
    /// <summary>Temps processeur cumulés (unités de 100 ns). Le temps noyau inclut le temps d'inactivité.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

    /// <summary>État de la mémoire physique et virtuelle.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    /// <summary>Structure MEMORYSTATUSEX ; le champ <see cref="Length"/> doit être renseigné avant l'appel.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    /// <summary>Table des interfaces réseau (MIB_IF_TABLE2), à libérer par <see cref="FreeMibTable"/>.</summary>
    [LibraryImport("iphlpapi.dll")]
    internal static partial uint GetIfTable2(out nint table);

    /// <summary>Libère une table allouée par les fonctions d'aide IP.</summary>
    [LibraryImport("iphlpapi.dll")]
    internal static partial void FreeMibTable(nint memory);

    /// <summary>Indicateurs de MIB_IF_ROW2.InterfaceAndOperStatusFlags.</summary>
    [Flags]
    internal enum InterfaceFlags : byte
    {
        None = 0,
        HardwareInterface = 1,
        FilterInterface = 2,
        ConnectorPresent = 4,
    }

    /// <summary>
    /// Structure MIB_IF_ROW2 (netioapi.h), 1352 octets en 64 bits ; la taille est vérifiée par un test.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal unsafe struct MibIfRow2
    {
        public ulong InterfaceLuid;
        public uint InterfaceIndex;
        public Guid InterfaceGuid;
        public fixed char Alias[257];
        public fixed char Description[257];
        public uint PhysicalAddressLength;
        public fixed byte PhysicalAddress[32];
        public fixed byte PermanentPhysicalAddress[32];
        public uint Mtu;
        public uint Type;
        public uint TunnelType;
        public uint MediaType;
        public uint PhysicalMediumType;
        public uint AccessType;
        public uint DirectionType;
        public InterfaceFlags Flags;
        public uint OperStatus;
        public uint AdminStatus;
        public uint MediaConnectState;
        public Guid NetworkGuid;
        public uint ConnectionType;
        public ulong TransmitLinkSpeed;
        public ulong ReceiveLinkSpeed;
        public ulong InOctets;
        public ulong InUcastPkts;
        public ulong InNUcastPkts;
        public ulong InDiscards;
        public ulong InErrors;
        public ulong InUnknownProtos;
        public ulong InUcastOctets;
        public ulong InMulticastOctets;
        public ulong InBroadcastOctets;
        public ulong OutOctets;
        public ulong OutUcastPkts;
        public ulong OutNUcastPkts;
        public ulong OutDiscards;
        public ulong OutErrors;
        public ulong OutUcastOctets;
        public ulong OutMulticastOctets;
        public ulong OutBroadcastOctets;
        public ulong OutQLen;
    }
}
