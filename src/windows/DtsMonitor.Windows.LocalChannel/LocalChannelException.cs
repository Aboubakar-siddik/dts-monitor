namespace DtsMonitor.Windows.LocalChannel;

/// <summary>Échec du canal local : service absent, service non reconnu ou message invalide.</summary>
public sealed class LocalChannelException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public LocalChannelException()
    {
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    public LocalChannelException(string message)
        : base(message)
    {
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    /// <param name="innerException">Cause.</param>
    public LocalChannelException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
