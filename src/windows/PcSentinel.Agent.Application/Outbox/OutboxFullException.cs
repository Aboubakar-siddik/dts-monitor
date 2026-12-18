namespace PcSentinel.Agent.Application.Outbox;

/// <summary>
/// Levée lorsque l'écriture de nouveaux lots dépasserait le quota de la boîte d'envoi.
/// Aucun lot existant n'est supprimé : les nouvelles données sont refusées de façon explicite.
/// </summary>
public sealed class OutboxFullException : Exception
{
    /// <summary>Crée l'exception avec un message par défaut.</summary>
    public OutboxFullException()
        : base("La boîte d'envoi a atteint son quota : nouveaux lots refusés.")
    {
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    public OutboxFullException(string message)
        : base(message)
    {
    }

    /// <summary>Crée l'exception avec une cause.</summary>
    /// <param name="message">Message.</param>
    /// <param name="innerException">Cause.</param>
    public OutboxFullException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
