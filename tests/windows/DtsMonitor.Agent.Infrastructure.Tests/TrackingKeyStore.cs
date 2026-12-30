using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Infrastructure.Identity;

namespace DtsMonitor.Agent.Infrastructure.Tests;

/// <summary>Magasin de clés réel (TPM ou logiciel) qui supprime toutes les clés de test restantes en fin de test.</summary>
internal sealed class TrackingKeyStore : IMachineKeyStore, IDisposable
{
    private readonly CngMachineKeyStore _inner = new("DtsMonitorTest-");
    private readonly List<KeyReference> _created = [];

    public IReadOnlyList<KeyReference> Created => _created;

    public KeyReference CreateKey()
    {
        var key = _inner.CreateKey();
        _created.Add(key);
        return key;
    }

    public string CreateCertificateRequest(KeyReference key, Guid subjectId) => _inner.CreateCertificateRequest(key, subjectId);

    public byte[] Sign(KeyReference key, ReadOnlySpan<byte> data) => _inner.Sign(key, data);

    public bool Exists(KeyReference key) => _inner.Exists(key);

    public void Delete(KeyReference key) => _inner.Delete(key);

    public CertificateInfo InspectCertificate(KeyReference key, string certificatePem) => _inner.InspectCertificate(key, certificatePem);

    public void Dispose()
    {
        foreach (var key in _created)
        {
            _inner.Delete(key);
        }
    }
}
