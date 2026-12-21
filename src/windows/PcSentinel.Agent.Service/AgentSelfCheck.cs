using System.Security.Cryptography;
using System.Security.Principal;
using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Application.Inventory;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Agent.Infrastructure.Collection;
using PcSentinel.Agent.Infrastructure.Identity;
using PcSentinel.Agent.Infrastructure.Inventory;
using PcSentinel.Agent.Infrastructure.Storage;

namespace PcSentinel.Agent.Service;

/// <summary>Résultat d'un contrôle de l'autodiagnostic.</summary>
/// <param name="Name">Contrôle.</param>
/// <param name="Succeeded">Contrôle réussi.</param>
/// <param name="Detail">Détail lisible, sans donnée sensible.</param>
internal sealed record SelfCheckItem(string Name, bool Succeeded, string Detail);

/// <summary>
/// Autodiagnostic exécuté au démarrage sous le compte réel du service : il vérifie concrètement les droits dont
/// l'agent a besoin (base, DPAPI, clé TPM, mesures, inventaire), sans transmettre aucune donnée.
/// </summary>
internal static class AgentSelfCheck
{
    public static async Task<IReadOnlyList<SelfCheckItem>> RunAsync(AgentDatabase database, int schemaVersion, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var items = new List<SelfCheckItem>();

        using (var windowsIdentity = WindowsIdentity.GetCurrent())
        {
            var elevated = new WindowsPrincipal(windowsIdentity).IsInRole(WindowsBuiltInRole.Administrator);
            items.Add(new SelfCheckItem("Compte", true, $"{windowsIdentity.Name}{(elevated ? " (administrateur)" : string.Empty)}"));
        }

        items.Add(new SelfCheckItem("Base locale", true, $"{database.FilePath}, schéma version {schemaVersion}"));
        items.Add(Try("Chiffrement DPAPI", () =>
        {
            var protector = new DpapiContentProtector();
            var probe = RandomNumberGenerator.GetBytes(32);
            return protector.Unprotect(protector.Protect(probe)).AsSpan().SequenceEqual(probe) ? "aller-retour réussi" : throw new CryptographicException("Contenu différent.");
        }));
        items.Add(Try("Clé de l'agent", () =>
        {
            var keys = new CngMachineKeyStore("PcSentinel-Diag-");
            var key = keys.CreateKey();
            try
            {
                keys.Sign(key, "diagnostic"u8);
                return key.Protection == KeyProtection.Tpm ? "puce TPM utilisable" : "puce TPM indisponible : clé logicielle non exportable";
            }
            finally
            {
                keys.Delete(key);
            }
        }));

        var runner = new MeasurementCollectionRunner(
            [
                new CpuUsageCollector(new WindowsSystemTimesSource()),
                new MemoryCollector(new WindowsMemoryStatusSource()),
                new VolumeCollector(new WindowsVolumeSource()),
                new NetworkThroughputCollector(new WindowsNetworkCounterSource()),
            ],
            timeProvider,
            TimeSpan.FromSeconds(5));
        var measured = await runner.RunAsync(cancellationToken).ConfigureAwait(false);
        items.Add(new SelfCheckItem(
            "Mesures",
            measured.Failures.Count == 0,
            measured.Failures.Count == 0
                ? $"{measured.Observations.Count} observation(s)"
                : string.Join(" ; ", measured.Failures.Select(f => $"{f.Collector} : {f.Reason}"))));

        var inventory = await new InventoryCollector(
            [
                new SystemSection(), new BoardSection(), new ProcessorSection(), new MemorySection(), new GraphicsSection(),
                new DiskSection(), new VolumeSection(), new NetworkSection(), new SoftwareSection(),
            ],
            new HostNameSource(),
            timeProvider,
            TimeSpan.FromSeconds(30)).CollectAsync(cancellationToken).ConfigureAwait(false);
        var failedSections = inventory.Sections.Where(s => s.Failure is not null).ToArray();
        items.Add(new SelfCheckItem(
            "Inventaire",
            failedSections.Length == 0,
            $"{inventory.Snapshot.Items.Count} élément(s) ; " + string.Join(", ", inventory.Sections.Select(s => $"{s.Section} {(s.Failure is null ? s.ItemCount.ToString(System.Globalization.CultureInfo.InvariantCulture) : "échec : " + s.Failure)}"))));

        return items;
    }

    private static SelfCheckItem Try(string name, Func<string> check)
    {
        try
        {
            return new SelfCheckItem(name, true, check());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new SelfCheckItem(name, false, $"{exception.GetType().Name} : {exception.Message}");
        }
    }
}
