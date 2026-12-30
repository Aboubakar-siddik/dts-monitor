using Microsoft.Data.Sqlite;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Agent.Infrastructure.Storage;

namespace DtsMonitor.Agent.Infrastructure.Tests;

[Trait("Category", "Windows")]
public sealed class SqliteIdentityStoreTests
{
    private static readonly TrustFingerprint Trust = TrustFingerprint.Parse(new string('D', 64));
    private static readonly EdgeAddress Address = EdgeAddress.Parse("https://192.168.1.10:8443");
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    private static InstallationRecord Installation(string key) =>
        new(Guid.CreateVersion7(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Address, Trust,
            new KeyReference(key, KeyProtection.Tpm), "-----BEGIN CERTIFICATE-----\nX\n-----END CERTIFICATE-----",
            StorageFixture.Start.AddDays(120), InstallationStatus.Active, StorageFixture.Start);

    private static CollectionPolicy Policy(long revision) => CollectionPolicy.LocalDefault.Evaluate(revision, 30, 60, 24).Effective;

    [Fact]
    public async Task Une_demande_en_attente_est_conservee_puis_terminee_avec_l_installation_et_sa_politique()
    {
        await using var store = await StorageFixture.CreateAsync(withInstallation: false);
        var identity = new SqliteIdentityStore(store.Database);
        var pending = new PendingEnrollment(Guid.CreateVersion7(), Address, Trust, new KeyReference("cle-1", KeyProtection.Tpm), StorageFixture.Start);
        var installation = Installation("cle-1");

        await identity.SavePendingAsync(pending, _cancellation);
        var reloaded = await identity.GetPendingAsync(_cancellation);
        await identity.CompleteAsync(pending.RequestId, installation, Policy(1), _cancellation);

        Assert.Equal(pending, reloaded);
        Assert.Null(await identity.GetPendingAsync(_cancellation));
        Assert.Equal(installation, await identity.GetCurrentAsync(_cancellation));
        Assert.Equal(Policy(1), await new SqlitePolicyStore(store.Database, installation.Id, store.Time).LoadActiveAsync(_cancellation));
        Assert.Equal("completed", await store.ScalarAsync("SELECT statut FROM demande;"));
    }

    [Fact]
    public async Task Un_reenrolement_remplace_l_installation_et_ne_laisse_qu_une_installation_et_une_politique_actives()
    {
        await using var store = await StorageFixture.CreateAsync(withInstallation: false);
        var identity = new SqliteIdentityStore(store.Database);
        var first = Installation("cle-1");
        var second = Installation("cle-2");
        var firstRequest = new PendingEnrollment(Guid.CreateVersion7(), Address, Trust, first.Key, StorageFixture.Start);
        var secondRequest = new PendingEnrollment(Guid.CreateVersion7(), Address, Trust, second.Key, StorageFixture.Start);

        await identity.SavePendingAsync(firstRequest, _cancellation);
        await identity.CompleteAsync(firstRequest.RequestId, first, Policy(3), _cancellation);
        await identity.MarkRevokedAsync(first.Id, _cancellation);
        var revoked = await identity.GetCurrentAsync(_cancellation);
        await identity.SavePendingAsync(secondRequest, _cancellation);
        await identity.CompleteAsync(secondRequest.RequestId, second, Policy(1), _cancellation);

        Assert.Equal(InstallationStatus.Revoked, revoked!.Status);
        Assert.Equal(second, await identity.GetCurrentAsync(_cancellation));
        Assert.Equal("retired", await store.ScalarAsync("SELECT statut FROM installation WHERE id = $id;", ("$id", first.Id.ToString())));
        Assert.Equal(1L, await store.ScalarAsync("SELECT count(*) FROM politique WHERE active = 1;"));
    }

    [Fact]
    public async Task Le_renouvellement_remplace_la_cle_et_le_certificat()
    {
        await using var store = await StorageFixture.CreateAsync(withInstallation: false);
        var identity = new SqliteIdentityStore(store.Database);
        var installation = Installation("cle-1");
        var request = new PendingEnrollment(Guid.CreateVersion7(), Address, Trust, installation.Key, StorageFixture.Start);
        await identity.SavePendingAsync(request, _cancellation);
        await identity.CompleteAsync(request.RequestId, installation, Policy(1), _cancellation);
        var newKey = new KeyReference("cle-2", KeyProtection.Software);

        await identity.ReplaceCertificateAsync(installation.Id, newKey, "NOUVEAU", StorageFixture.Start.AddDays(200), _cancellation);

        var current = await identity.GetCurrentAsync(_cancellation);
        Assert.Equal(installation with { Key = newKey, CertificatePem = "NOUVEAU", CertificateExpiresAt = StorageFixture.Start.AddDays(200) }, current);
    }

    [Fact]
    public async Task Une_empreinte_mal_formee_est_refusee_par_la_base()
    {
        await using var store = await StorageFixture.CreateAsync();

        await Assert.ThrowsAsync<SqliteException>(() => store.ExecuteAsync("UPDATE installation SET empreinte_serveur = 'abc';"));
    }

    [Fact]
    public async Task Une_base_en_version_1_est_migree_en_version_2_sans_perte()
    {
        var directory = StorageFixture.NewDirectory();
        AgentDataDirectory.EnsureProtected(directory);
        var file = Path.Combine(directory, AgentDatabase.FileName);
        try
        {
            await using (var connection = new SqliteConnection($"Data Source={file};Pooling=False"))
            {
                await connection.OpenAsync(_cancellation);
                await using var command = connection.CreateCommand();
                command.CommandText = AgentSchemaAccess.Version1 + "\nPRAGMA user_version = 1;\n" +
                    "INSERT INTO installation (id, org_ref, edge_ref, bien_ref, adresse, cle_ref, statut, cree_le) " +
                    "VALUES ('11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222', '33333333-3333-3333-3333-333333333333', '44444444-4444-4444-4444-444444444444', 'https://edge.local/', 'tpm:k', 'revoked', 0);";
                await command.ExecuteNonQueryAsync(_cancellation);
            }

            var database = new AgentDatabase(directory);
            var version = await database.InitializeAsync(_cancellation);

            Assert.Equal(2, version);
            await using var check = await database.OpenAsync(_cancellation);
            await using var query = check.CreateCommand();
            query.CommandText = "SELECT statut, empreinte_serveur IS NULL FROM installation;";
            await using var reader = await query.ExecuteReaderAsync(_cancellation);
            Assert.True(await reader.ReadAsync(_cancellation));
            Assert.Equal("revoked", reader.GetString(0));
            Assert.Equal(1L, reader.GetInt64(1));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }
}
