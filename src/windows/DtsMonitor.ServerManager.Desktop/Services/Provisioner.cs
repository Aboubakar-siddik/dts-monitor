using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DtsMonitor.ServerManager.Desktop.Services;

/// <summary>Demande transmise au programme de préparation de la base (par l'entrée standard).</summary>
internal sealed record ProvisionRequest(
    string Host,
    int Port,
    string AdminUser,
    string AdminPassword,
    string Database,
    string OwnerUser,
    string OwnerPassword,
    string AppUser,
    string AppPassword);

/// <summary>Résultat de la préparation, sans aucun mot de passe.</summary>
internal sealed record ProvisionResult(bool Ok, string? Code, string? Message, string? ServerVersion, bool DatabaseCreated);

/// <summary>Préparation de la base du serveur (G1).</summary>
internal interface IProvisioner
{
    Task<ProvisionResult> ProvisionAsync(ProvisionRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Lance <c>node main-provision.js</c> du serveur installé ; la demande, mots de passe compris, passe par l'entrée
/// standard (jamais par la ligne de commande, visible des autres processus).
/// </summary>
internal sealed class NodeProvisioner(ManagerEnvironment environment) : IProvisioner
{
    public async Task<ProvisionResult> ProvisionAsync(ProvisionRequest request, CancellationToken cancellationToken)
    {
        if (!File.Exists(environment.NodePath) || !File.Exists(environment.ProvisionScript))
        {
            return new ProvisionResult(false, "NOT_INSTALLED", $"Serveur non installé dans {environment.InstallDirectory}.", null, false);
        }

        var start = new ProcessStartInfo(environment.NodePath)
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(environment.ProvisionScript))!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add(environment.ProvisionScript);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Node non démarré.");
        await process.StandardInput.WriteAsync(JsonSerializer.Serialize(request, ProvisionJsonContext.Default.ProvisionRequest).AsMemory(), cancellationToken).ConfigureAwait(false);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return new ProvisionResult(false, "TIMEOUT", "La préparation de la base n'a pas abouti en 90 s.", null, false);
        }

        var line = (await output.ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        try
        {
            return line is null
                ? new ProvisionResult(false, "FAILED", "Aucune réponse : " + (await errors.ConfigureAwait(false)).Trim(), null, false)
                : JsonSerializer.Deserialize(line, ProvisionJsonContext.Default.ProvisionResult)!;
        }
        catch (JsonException)
        {
            return new ProvisionResult(false, "FAILED", "Réponse illisible du programme de préparation.", null, false);
        }
    }
}

/// <summary>Sérialisation des échanges avec le programme de préparation.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ProvisionRequest))]
[JsonSerializable(typeof(ProvisionResult))]
internal sealed partial class ProvisionJsonContext : JsonSerializerContext;
