using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DtsMonitor.Agent.Infrastructure.Storage;

/// <summary>Chiffrement des contenus stockés localement.</summary>
public interface IContentProtector
{
    /// <summary>Chiffre des octets.</summary>
    /// <param name="plaintext">Octets en clair.</param>
    /// <returns>Octets chiffrés.</returns>
    byte[] Protect(ReadOnlySpan<byte> plaintext);

    /// <summary>Déchiffre des octets.</summary>
    /// <param name="protectedData">Octets chiffrés.</param>
    /// <returns>Octets en clair.</returns>
    /// <exception cref="CryptographicException">Contenu altéré ou chiffré par un autre compte.</exception>
    byte[] Unprotect(ReadOnlySpan<byte> protectedData);
}

/// <summary>
/// Chiffrement DPAPI (API Windows) lié au compte qui exécute l'agent, avec une entropie propre à DTS Monitor.
/// Un autre compte, ou une autre machine, ne peut pas déchiffrer les contenus (décision A4).
/// </summary>
public sealed partial class DpapiContentProtector : IContentProtector
{
    private const int UiForbidden = 0x1;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DtsMonitor.Agent.Batch.v1");

    /// <inheritdoc />
    public byte[] Protect(ReadOnlySpan<byte> plaintext) => Transform(plaintext, protect: true);

    /// <inheritdoc />
    public byte[] Unprotect(ReadOnlySpan<byte> protectedData) => Transform(protectedData, protect: false);

    private static unsafe byte[] Transform(ReadOnlySpan<byte> input, bool protect)
    {
        if (input.IsEmpty)
        {
            throw new ArgumentException("Le contenu ne peut pas être vide.", nameof(input));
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
                    ? CryptProtectData(in inputBlob, null, in entropyBlob, 0, 0, UiForbidden, out output)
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
