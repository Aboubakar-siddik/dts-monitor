using System.Security.Cryptography.X509Certificates;
using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Infrastructure.Transport;

namespace DtsMonitor.Agent.Infrastructure.Identity;

/// <summary>
/// Certificat client de l'installation active, associé à sa clé non exportable. Suit automatiquement les
/// renouvellements ; aucun certificat n'est présenté avant l'enrôlement ni après révocation.
/// </summary>
public sealed class InstallationCertificateSource : IClientCertificateSource, IDisposable
{
    private readonly IdentityState _identity;
    private readonly Lock _gate = new();
    private (string Key, string Pem)? _loadedFor;
    private X509Certificate2? _certificate;

    /// <summary>Crée la source.</summary>
    /// <param name="identity">Installation courante.</param>
    public InstallationCertificateSource(IdentityState identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        _identity = identity;
    }

    /// <inheritdoc />
    public X509Certificate2? Current
    {
        get
        {
            var installation = _identity.Current;
            if (installation is not { Status: InstallationStatus.Active })
            {
                return null;
            }

            lock (_gate)
            {
                var wanted = (installation.Key.Name, installation.CertificatePem);
                if (_loadedFor != wanted)
                {
                    // L'ancien certificat n'est pas libéré ici : une négociation TLS en cours peut encore l'utiliser.
                    _certificate = CngMachineKeyStore.LoadCertificateWithKey(installation.Key, installation.CertificatePem);
                    _loadedFor = wanted;
                }

                return _certificate;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _certificate?.Dispose();
            _certificate = null;
            _loadedFor = null;
        }
    }
}
