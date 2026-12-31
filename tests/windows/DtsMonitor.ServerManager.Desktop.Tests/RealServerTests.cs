using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using DtsMonitor.Server.Common;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.Tests;

/// <summary>
/// Bout en bout réel : préparation de la base par le programme du serveur (PostgreSQL Docker de développement),
/// configuration chiffrée, vrai serveur Node du paquet, puis API d'administration par le client du gestionnaire.
/// Ignoré si le paquet (artifacts/edge-payload) ou le compte administrateur Docker (.env) manque.
/// </summary>
[Trait("Category", "EndToEnd")]
public sealed class RealServerTests : IDisposable
{
    private readonly string _root = VisualRenderingTests.FindRoot();
    private readonly string _data = Path.Combine(Path.GetTempPath(), "dts-manager-tests", Guid.NewGuid().ToString("N"));
    private readonly string _suffix = Guid.NewGuid().ToString("N")[..8];
    private readonly CancellationToken _cancellation = TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public async Task L_assistant_prepare_une_vraie_base_puis_le_gestionnaire_pilote_le_vrai_serveur()
    {
        var payload = Path.Combine(_root, "artifacts", "edge-payload");
        var env = ReadDotEnv(Path.Combine(_root, ".env"));
        Assert.SkipUnless(File.Exists(Path.Combine(payload, "node", "node.exe")), "Paquet du serveur absent (tools/edge/prepare-edge-payload.mjs).");
        Assert.SkipUnless(env.ContainsKey("DTS_MONITOR_DOCKER_ADMIN_PASSWORD"), "PostgreSQL Docker de développement non configuré (.env).");
        var port = int.Parse(env.GetValueOrDefault("DTS_MONITOR_DB_DOCKER_PORT", "15432"), CultureInfo.InvariantCulture);
        var database = $"pcs_mgr_{_suffix}";
        var paths = new EdgePaths(_data);
        var environment = new ManagerEnvironment(payload, paths);

        var refused = await new NodeProvisioner(environment).ProvisionAsync(
            new ProvisionRequest("127.0.0.1", port, "dts_monitor_admin", "mauvais", database, $"pcs_mgr_owner_{_suffix}", new string('a', 32), $"pcs_mgr_app_{_suffix}", new string('b', 32)),
            _cancellation);
        Assert.Equal((false, "AUTH_FAILED"), (refused.Ok, refused.Code));

        var ownerPassword = "Own3r" + Guid.NewGuid().ToString("N");
        var appPassword = "App" + Guid.NewGuid().ToString("N");
        var result = await new NodeProvisioner(environment).ProvisionAsync(
            new ProvisionRequest("127.0.0.1", port, "dts_monitor_admin", env["DTS_MONITOR_DOCKER_ADMIN_PASSWORD"], database, $"pcs_mgr_owner_{_suffix}", ownerPassword, $"pcs_mgr_app_{_suffix}", appPassword),
            _cancellation);
        Process? server = null;
        try
        {
            Assert.True(result.Ok, result.Message);
            Assert.True(result.DatabaseCreated);

            var adminPort = FreePort();
            EdgeConfigStore.Save(paths, new EdgeConfig(
                new EdgeDatabaseConfig("127.0.0.1", port, database, "edge",
                    new EdgeDatabaseRole($"pcs_mgr_owner_{_suffix}", MachineSecretProtector.Protect(ownerPassword)),
                    new EdgeDatabaseRole($"pcs_mgr_app_{_suffix}", MachineSecretProtector.Protect(appPassword))),
                new EdgeAgentEndpoint("127.0.0.1", FreePort()),
                new EdgeAdminEndpoint(adminPort)));

            server = StartServer(payload, ownerPassword, appPassword);
            using var client = new EdgeAdminClient(paths);
            EdgeStatus? status = null;
            // Démarrage de Node : jusqu'à 2 min quand toute la suite tourne en parallèle.
            for (var attempt = 0; attempt < 480 && status is null; attempt++)
            {
                try
                {
                    status = await client.GetStatusAsync(_cancellation);
                }
                catch (EdgeAdminException) when (!server.HasExited)
                {
                    await Task.Delay(250, _cancellation);
                }
            }

            Assert.NotNull(status);
            Assert.True(status.Database.Reachable);
            Assert.Equal(database, status.Database.Name);
            Assert.Matches("^[0-9A-F]{64}$", status.Trust.AuthorityFingerprint);

            var invitation = await client.CreateInvitationAsync(null, null, _cancellation);
            Assert.Matches("^[2-9A-HJ-NP-Z]{4}(-[2-9A-HJ-NP-Z]{4}){3}$", invitation.OneTimeCode);
            Assert.Empty(await client.GetInstallationsAsync(_cancellation));
            var unknown = await Assert.ThrowsAsync<EdgeAdminException>(() => client.RevokeAsync(Guid.NewGuid().ToString(), "test", _cancellation));
            Assert.Equal("INSTALLATION_UNKNOWN", unknown.Code);

            // Parc (lot 5.5) : organisation, site, groupe, poste sans agent, renommage, affectation, cycle de vie, QR.
            var organization = await client.CreateOrganizationAsync("DTS SARL", _cancellation);
            Assert.Contains(await client.GetOrganizationsAsync(_cancellation), item => item.Id == organization.Id && item.Status == "active");
            client.OrganizationId = organization.Id;
            var site = await client.CreateSiteAsync(new SiteInput("Agence Garoua", "GAR", "Africa/Douala", 9.3, 13.4), _cancellation);
            var group = await client.CreateGroupAsync(new GroupInput("Comptabilité", site.Id), _cancellation);
            var other = await client.CreateGroupAsync(new GroupInput("Informatique", site.Id), _cancellation);
            Assert.Equal(["Agence Garoua", "Comptabilité", "Informatique"], (await client.GetLocationsAsync(false, _cancellation)).Select(item => item.Name));
            var duplicate = await Assert.ThrowsAsync<EdgeAdminException>(() => client.CreateSiteAsync(new SiteInput("Autre", "GAR", "UTC"), _cancellation));
            Assert.Equal("PREFIX_TAKEN", duplicate.Code);

            var asset = await client.CreateAssetAsync(new AssetInput("PC accueil", group.Id, "SN-1", "Accueil", ["Portable"], "inStock"), _cancellation);
            Assert.Equal(("GAR-PC-0001", "notEnrolled", "inStock"), (asset.AssetNumber, asset.Agent, asset.Lifecycle));
            Assert.Equal(["portable"], asset.Tags);
            asset = await client.UpdateAssetAsync(asset.Id, asset.Revision, new AssetUpdate("PC-ACCUEIL-01", ["portable", "accueil"], "SN-2"), _cancellation);
            Assert.Equal(("PC-ACCUEIL-01", "SN-2"), (asset.Name, asset.Serial));
            var stale = await Assert.ThrowsAsync<EdgeAdminException>(() => client.UpdateAssetAsync(asset.Id, asset.Revision - 1, new AssetUpdate("X", []), _cancellation));
            Assert.Equal("PRECONDITION_FAILED", stale.Code);
            asset = await client.AssignAsync(asset.Id, asset.Revision, new AssignmentInput(other.Id, "Mutation", "Awa Bello"), _cancellation);
            Assert.Equal((other.Id, "Awa Bello"), (asset.GroupId, asset.Responsible));
            asset = await client.ChangeLifecycleAsync(asset.Id, asset.Revision, new LifecycleChange("maintenance", "Réparation", "2099-01-01T08:00:00Z"), _cancellation);
            Assert.Equal(("maintenance", true), (asset.Lifecycle, asset.Maintenance));
            Assert.Equal(2, (await client.GetAssignmentsAsync(asset.Id, _cancellation)).Count);
            Assert.Contains(await client.GetAssetEventsAsync(asset.Id, _cancellation), item => item.Kind == "renamed");
            Assert.Null(await client.GetLabelAsync(asset.Id, _cancellation));
            var label = await client.IssueLabelAsync(asset.Id, _cancellation);
            Assert.Equal(("GAR-PC-0001", "DTS SARL"), (label.AssetNumber, label.OrganizationName));
            Assert.Equal("active", (await client.LookupLabelAsync(label.Reference, _cancellation)).Status);
            Assert.Equal(["GAR-PC-0001"], (await client.GetAssetsAsync(new AssetQuery(Search: "accueil", Tag: "portable"), _cancellation)).Select(item => item.AssetNumber));
            Assert.Equal(["accueil", "portable"], await client.GetTagsAsync(_cancellation));
            var reenroll = await client.CreateInvitationAsync(null, asset.Id, _cancellation);
            Assert.Equal((other.Id, asset.Id), (reenroll.GroupId, reenroll.AssetId));
            Assert.Empty(await client.GetRefusalsAsync(_cancellation));

            var empty = await client.CreateGroupAsync(new GroupInput("Direction", site.Id), _cancellation);
            await client.DeleteAsync("groups", empty.Id, empty.Revision, _cancellation);
            var inUse = await Assert.ThrowsAsync<EdgeAdminException>(() => client.SetArchivedAsync("groups", other.Id, other.Revision, archived: true, _cancellation));
            Assert.Equal("GROUP_NOT_EMPTY", inUse.Code);
            var archivedRevision = await client.SetArchivedAsync("groups", group.Id, group.Revision, archived: true, _cancellation);
            Assert.Equal(group.Revision + 1, archivedRevision);
            client.OrganizationId = null;
            Assert.Empty(await client.GetAssetsAsync(new AssetQuery(), _cancellation));
        }
        finally
        {
            if (server is { HasExited: false })
            {
                server.Kill(entireProcessTree: true);
                await server.WaitForExitAsync(CancellationToken.None);
            }

            server?.Dispose();
            Cleanup(payload, port, env["DTS_MONITOR_DOCKER_ADMIN_PASSWORD"], database);
        }
    }

    private Process StartServer(string payload, string ownerPassword, string appPassword)
    {
        var start = new ProcessStartInfo(Path.Combine(payload, "node", "node.exe"))
        {
            WorkingDirectory = Path.Combine(payload, "app"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(Path.Combine(payload, "app", "dist", "main-api.js"));
        start.Environment["DTS_MONITOR_EDGE_DATA_DIR"] = _data;
        start.Environment["DTS_MONITOR_DB_OWNER_PASSWORD"] = ownerPassword;
        start.Environment["DTS_MONITOR_DB_APP_PASSWORD"] = appPassword;
        start.Environment["NO_COLOR"] = "1";
        var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private void Cleanup(string payload, int port, string adminPassword, string database)
    {
        var start = new ProcessStartInfo(Path.Combine(payload, "node", "node.exe"))
        {
            WorkingDirectory = Path.Combine(payload, "app"),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-e");
        start.ArgumentList.Add($$"""
            const { Client } = require('pg');
            const c = new Client({ host: '127.0.0.1', port: {{port}}, user: 'dts_monitor_admin', password: process.env.DTS_PASSWORD, database: 'postgres' });
            c.connect()
              .then(() => c.query('DROP DATABASE IF EXISTS {{database}} WITH (FORCE)'))
              .then(() => c.query('DROP ROLE IF EXISTS pcs_mgr_owner_{{_suffix}}'))
              .then(() => c.query('DROP ROLE IF EXISTS pcs_mgr_app_{{_suffix}}'))
              .then(() => c.end());
            """);
        start.Environment["DTS_PASSWORD"] = adminPassword;
        using var process = Process.Start(start)!;
        process.WaitForExit(30_000);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static Dictionary<string, string> ReadDotEnv(string path) =>
        File.Exists(path)
            ? File.ReadAllLines(path)
                .Where(line => line.Contains('=', StringComparison.Ordinal) && !line.TrimStart().StartsWith('#'))
                .Select(line => line.Split('=', 2))
                .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.Ordinal)
            : [];
}
