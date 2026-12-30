using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DtsMonitor.Server.Common;

/// <summary>
/// Chiffrement DPAPI lié à la machine (G2) : le service hôte, sous son compte virtuel, déchiffre ce que le gestionnaire
/// a chiffré en administrateur. Le fichier qui contient les secrets reste réservé aux Administrateurs et au service.
/// </summary>
public static partial class MachineSecretProtector
{
    private const int UiForbidden = 0x1;
    private const int LocalMachine = 0x4;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DtsMonitor.Edge.Config.v1");

    /// <summary>Chiffre un secret.</summary>
    /// <param name="secret">Secret en clair.</param>
    /// <returns>Secret chiffré, en base64.</returns>
    public static string Protect(string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        return Convert.ToBase64String(Transform(Encoding.UTF8.GetBytes(secret), protect: true));
    }

    /// <summary>Déchiffre un secret.</summary>
    /// <param name="protectedSecret">Secret chiffré, en base64.</param>
    /// <returns>Secret en clair.</returns>
    /// <exception cref="CryptographicException">Contenu altéré ou chiffré sur une autre machine.</exception>
    public static string Unprotect(string protectedSecret)
    {
        ArgumentException.ThrowIfNullOrEmpty(protectedSecret);
        byte[] data;
        try
        {
            data = Convert.FromBase64String(protectedSecret);
        }
        catch (FormatException exception)
        {
            throw new CryptographicException("Secret chiffré illisible.", exception);
        }

        return Encoding.UTF8.GetString(Transform(data, protect: false));
    }

    private static unsafe byte[] Transform(ReadOnlySpan<byte> input, bool protect)
    {
        if (input.IsEmpty)
        {
            throw new CryptographicException("Contenu vide.");
        }

        fixed (byte* inputPointer = input)
        fixed (byte* entropyPointer = Entropy)
        {
            var inputBlob = new DataBlob { Size = input.Length, Data = (nint)inputPointer };
            var entropyBlob = new DataBlob { Size = Entropy.Length, Data = (nint)entropyPointer };
            var output = default(DataBlob);
            try
            {
                var succeeded = protect
                    ? CryptProtectData(in inputBlob, null, in entropyBlob, 0, 0, UiForbidden | LocalMachine, out output)
                    : CryptUnprotectData(in inputBlob, 0, in entropyBlob, 0, 0, UiForbidden, out output);
                if (!succeeded)
                {
                    throw new CryptographicException(Marshal.GetLastPInvokeError());
                }

                return new ReadOnlySpan<byte>((void*)output.Data, output.Size).ToArray();
            }
            finally
            {
                if (output.Data != 0)
                {
                    new Span<byte>((void*)output.Data, output.Size).Clear();
                    LocalFree(output.Data);
                }
            }
        }
    }

    [LibraryImport("crypt32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(in DataBlob dataIn, string? description, in DataBlob entropy, nint reserved, nint prompt, int flags, out DataBlob dataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(in DataBlob dataIn, nint description, in DataBlob entropy, nint reserved, nint prompt, int flags, out DataBlob dataOut);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public nint Data;
    }
}
