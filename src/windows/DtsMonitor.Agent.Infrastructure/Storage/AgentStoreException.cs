namespace DtsMonitor.Agent.Infrastructure.Storage;

/// <summary>Nature d'un problème de stockage local.</summary>
public enum AgentStoreFailure
{
    /// <summary>Fichier illisible ou endommagé. Il n'est ni modifié ni supprimé automatiquement.</summary>
    Unreadable,

    /// <summary>Base créée par une version plus récente de l'agent.</summary>
    NewerSchema,

    /// <summary>Dossier de données accessible à des comptes non autorisés et impossible à corriger.</summary>
    InsecureLocation,
}

/// <summary>Problème de stockage local nécessitant une intervention ; le message ne contient aucune donnée collectée.</summary>
public sealed class AgentStoreException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public AgentStoreException()
    {
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    public AgentStoreException(string message)
        : base(message)
    {
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    /// <param name="innerException">Cause.</param>
    public AgentStoreException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Crée l'exception avec sa nature.</summary>
    /// <param name="failure">Nature du problème.</param>
    /// <param name="message">Message.</param>
    /// <param name="innerException">Cause éventuelle.</param>
    public AgentStoreException(AgentStoreFailure failure, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Failure = failure;
    }

    /// <summary>Nature du problème.</summary>
    public AgentStoreFailure Failure { get; }
}
