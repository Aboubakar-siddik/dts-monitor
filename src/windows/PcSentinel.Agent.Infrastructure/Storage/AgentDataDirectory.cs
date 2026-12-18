using System.Security.AccessControl;
using System.Security.Principal;

namespace PcSentinel.Agent.Infrastructure.Storage;

/// <summary>
/// Dossier des données de l'agent, réservé à SYSTEM, aux Administrateurs et au compte qui exécute l'agent
/// (compte virtuel du service en production). L'héritage des droits du dossier parent est coupé.
/// </summary>
public static class AgentDataDirectory
{
    private static readonly WellKnownSidType[] ForbiddenPrincipals =
    [
        WellKnownSidType.WorldSid,
        WellKnownSidType.AuthenticatedUserSid,
        WellKnownSidType.BuiltinUsersSid,
        WellKnownSidType.AnonymousSid,
        WellKnownSidType.InteractiveSid,
    ];

    /// <summary>Emplacement par défaut : <c>%ProgramData%\PcSentinel\Agent</c>.</summary>
    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PcSentinel", "Agent");

    /// <summary>Crée le dossier protégé, ou vérifie et corrige les droits d'un dossier existant.</summary>
    /// <param name="path">Chemin du dossier.</param>
    /// <exception cref="AgentStoreException">Droits trop larges impossibles à corriger.</exception>
    public static void EnsureProtected(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var directory = new DirectoryInfo(path);
        if (!directory.Exists)
        {
            directory.Create(BuildSecurity());
            return;
        }

        if (IsProtected(directory.GetAccessControl()))
        {
            return;
        }

        try
        {
            directory.SetAccessControl(BuildSecurity());
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or PrivilegeNotHeldException or InvalidOperationException)
        {
            throw new AgentStoreException(
                AgentStoreFailure.InsecureLocation,
                $"Le dossier {path} est accessible à des comptes non autorisés et ses droits ne peuvent pas être corrigés.",
                exception);
        }
    }

    /// <summary>Indique si des droits respectent la règle : héritage coupé, aucun accès pour les comptes génériques.</summary>
    /// <param name="security">Droits du dossier.</param>
    /// <returns><see langword="true"/> si les droits sont conformes.</returns>
    public static bool IsProtected(DirectorySecurity security)
    {
        ArgumentNullException.ThrowIfNull(security);
        if (!security.AreAccessRulesProtected)
        {
            return false;
        }

        var forbidden = ForbiddenPrincipals.Select(type => new SecurityIdentifier(type, null)).ToHashSet();
        return security
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .All(rule => rule.AccessControlType == AccessControlType.Deny || !forbidden.Contains((SecurityIdentifier)rule.IdentityReference));
    }

    private static DirectorySecurity BuildSecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        using var current = WindowsIdentity.GetCurrent();
        var principals = new[]
        {
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            current.User ?? throw new InvalidOperationException("Identité Windows courante sans identifiant."),
        };

        foreach (var principal in principals.Distinct())
        {
            security.AddAccessRule(new FileSystemAccessRule(
                principal,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        return security;
    }
}
