using System.Security.AccessControl;
using System.Security.Principal;
using DtsMonitor.Agent.Infrastructure.Storage;

namespace DtsMonitor.Agent.Infrastructure.Tests;

[Trait("Category", "Windows")]
public sealed class AgentDatabaseTests
{
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    [Fact]
    public async Task La_base_cree_les_sept_tables_en_mode_WAL_et_l_initialisation_est_rejouable()
    {
        await using var store = await StorageFixture.CreateAsync(withInstallation: false);

        var secondRun = await store.Database.InitializeAsync(_cancellation);

        var tables = (long)(await store.ScalarAsync("SELECT count(*) FROM sqlite_schema WHERE type = 'table';"))!;
        Assert.Equal(7, tables);
        Assert.Equal(AgentDatabase.LatestSchemaVersion, secondRun);
        Assert.Equal(2L, await store.ScalarAsync("PRAGMA user_version;"));
        Assert.Equal("wal", await store.ScalarAsync("PRAGMA journal_mode;"));
        Assert.Equal(1L, await store.ScalarAsync("PRAGMA foreign_keys;"));
        Assert.Equal(2L, await store.ScalarAsync("PRAGMA synchronous;"));
    }

    [Fact]
    public async Task Le_dossier_est_reserve_au_systeme_aux_administrateurs_et_au_compte_de_l_agent()
    {
        await using var store = await StorageFixture.CreateAsync(withInstallation: false);

        var security = new DirectoryInfo(store.Directory).GetAccessControl();
        var principals = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => (SecurityIdentifier)rule.IdentityReference)
            .ToHashSet();

        Assert.True(security.AreAccessRulesProtected);
        Assert.True(AgentDataDirectory.IsProtected(security));
        using var current = WindowsIdentity.GetCurrent();
        Assert.Contains(current.User!, principals);
        Assert.Contains(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), principals);
        Assert.Contains(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), principals);
        Assert.DoesNotContain(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), principals);
        Assert.DoesNotContain(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), principals);
    }

    [Fact]
    public async Task Un_dossier_existant_trop_ouvert_est_corrige()
    {
        var directory = StorageFixture.NewDirectory();
        Directory.CreateDirectory(directory);
        try
        {
            Assert.False(AgentDataDirectory.IsProtected(new DirectoryInfo(directory).GetAccessControl()));

            await new AgentDatabase(directory).InitializeAsync(_cancellation);

            Assert.True(AgentDataDirectory.IsProtected(new DirectoryInfo(directory).GetAccessControl()));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Un_fichier_illisible_est_signale_et_laisse_intact()
    {
        var directory = StorageFixture.NewDirectory();
        AgentDataDirectory.EnsureProtected(directory);
        var file = Path.Combine(directory, AgentDatabase.FileName);
        var garbage = Enumerable.Range(0, 8192).Select(index => (byte)(index * 7)).ToArray();
        await File.WriteAllBytesAsync(file, garbage, _cancellation);
        try
        {
            var error = await Assert.ThrowsAsync<AgentStoreException>(() => new AgentDatabase(directory).InitializeAsync(_cancellation));

            Assert.Equal(AgentStoreFailure.Unreadable, error.Failure);
            Assert.Equal(garbage, await File.ReadAllBytesAsync(file, _cancellation));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Une_base_plus_recente_que_l_agent_est_refusee()
    {
        await using var store = await StorageFixture.CreateAsync(withInstallation: false);
        await store.ExecuteAsync("PRAGMA user_version = 99;");

        var error = await Assert.ThrowsAsync<AgentStoreException>(() => store.Database.InitializeAsync(_cancellation));

        Assert.Equal(AgentStoreFailure.NewerSchema, error.Failure);
    }

    [Fact]
    public async Task Les_domaines_fermes_et_l_unicite_de_l_installation_active_sont_imposes_par_la_base()
    {
        await using var store = await StorageFixture.CreateAsync();

        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => store.ExecuteAsync(
            "INSERT INTO installation (id, org_ref, edge_ref, bien_ref, adresse, cle_ref, statut, cree_le) VALUES ($id, $id, $id, $id, 'x', 'y', 'active', 0);",
            ("$id", Guid.NewGuid().ToString())));
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => store.ExecuteAsync(
            "INSERT INTO etat_serie (installation_id, serie, mesure_le, valeur, unite, qualite) VALUES ($id, 'cpu', 0, NULL, 'percent', 'valid');",
            ("$id", store.InstallationId.ToString())));
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => store.ExecuteAsync(
            "INSERT INTO inventaire_envoye (installation_id, empreinte, mis_en_file_le) VALUES ($id, 'abc', 0);",
            ("$id", Guid.NewGuid().ToString())));
    }

    [Fact]
    public async Task Le_moteur_SQLite_embarque_accepte_les_tables_STRICT()
    {
        await using var store = await StorageFixture.CreateAsync(withInstallation: false);

        var version = Version.Parse((string)(await store.ScalarAsync("SELECT sqlite_version();"))!);

        Assert.True(version >= new Version(3, 37), $"SQLite {version} : 3.37 au minimum est requis pour les tables STRICT.");
    }

    [Fact]
    public void Le_chiffrement_DPAPI_restitue_le_contenu_et_refuse_un_contenu_altere()
    {
        var protector = new DpapiContentProtector();
        var plaintext = "{\"metric\":\"cpu.usage\"}"u8.ToArray();

        var protectedData = protector.Protect(plaintext);
        var tampered = protectedData.ToArray();
        tampered[^5] ^= 0xFF;

        Assert.False(protectedData.AsSpan().IndexOf("cpu.usage"u8) >= 0);
        Assert.Equal(plaintext, protector.Unprotect(protectedData));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => protector.Unprotect(tampered));
    }
}
