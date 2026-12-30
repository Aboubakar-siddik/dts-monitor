using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DtsMonitor.Windows.LocalChannel;

/// <summary>Trame : longueur sur 4 octets (petit-boutiste) suivie du JSON UTF-8, bornée à <see cref="LocalChannelProtocol.MaxMessageBytes"/>.</summary>
internal static class MessageFraming
{
    public static async Task WriteAsync<T>(Stream stream, T message, JsonTypeInfo<T> type, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, type);
        if (body.Length > LocalChannelProtocol.MaxMessageBytes)
        {
            throw new LocalChannelException("Message trop volumineux pour le canal local.");
        }

        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lit une trame ; <see langword="null"/> si l'autre extrémité a fermé le canal proprement.</summary>
    public static async Task<T?> ReadAsync<T>(Stream stream, JsonTypeInfo<T> type, CancellationToken cancellationToken)
        where T : class
    {
        var header = new byte[4];
        var read = await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (read == 0)
        {
            return null;
        }

        if (read < 4)
        {
            throw new LocalChannelException("Trame tronquée.");
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > LocalChannelProtocol.MaxMessageBytes)
        {
            throw new LocalChannelException("Taille de message invalide.");
        }

        var body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize(body, type) ?? throw new LocalChannelException("Message vide.");
        }
        catch (JsonException exception)
        {
            throw new LocalChannelException("Message illisible.", exception);
        }
    }
}
