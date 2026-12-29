using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using PcSentinel.Server.Common;

namespace PcSentinel.ServerManager.Desktop.Services;

/// <summary>API d'administration locale du serveur (127.0.0.1, jeton).</summary>
internal interface IEdgeAdminClient
{
    Task<EdgeStatus> GetStatusAsync(CancellationToken cancellationToken);

    Task<EnrollmentInvitation> CreateInvitationAsync(string? groupId, CancellationToken cancellationToken);

    Task<IReadOnlyList<InstallationSummary>> GetInstallationsAsync(CancellationToken cancellationToken);

    Task<InstallationDetail> GetInstallationAsync(string installationId, CancellationToken cancellationToken);

    Task<RevocationReceipt> RevokeAsync(string installationId, string reason, CancellationToken cancellationToken);

    /// <summary>Incidents (actifs seulement si demandé, d'un bien si précisé), toutes pages lues.</summary>
    Task<IReadOnlyList<IncidentItem>> GetIncidentsAsync(bool activeOnly, string? assetId, CancellationToken cancellationToken);

    /// <summary>Incident et transitions.</summary>
    Task<IncidentDetail> GetIncidentAsync(string incidentId, CancellationToken cancellationToken);

    /// <summary>Décision sur un incident à la révision connue (If-Match).</summary>
    Task<IncidentItem> ChangeIncidentAsync(string incidentId, long revision, string action, string? comment, CancellationToken cancellationToken);

    /// <summary>Règles d'alerte actives.</summary>
    Task<IReadOnlyList<RuleItem>> GetRulesAsync(CancellationToken cancellationToken);

    /// <summary>Modification d'une règle (nouvelle version).</summary>
    Task<RuleItem> UpdateRuleAsync(string code, RuleUpdateRequest update, CancellationToken cancellationToken);

    /// <summary>Points d'un indicateur d'un bien sur une période, toutes pages lues (niveau choisi par le serveur).</summary>
    Task<IReadOnlyList<SeriesPoint>> GetSeriesAsync(string assetId, string metric, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken);
}

/// <summary>Erreur de l'API d'administration : serveur arrêté, jeton absent, refus.</summary>
/// <param name="message">Message lisible.</param>
/// <param name="code">Code du serveur, le cas échéant.</param>
internal sealed class EdgeAdminException(string message, string? code = null) : Exception(message)
{
    public string? Code { get; } = code;
}

/// <summary>
/// Client HTTP de l'API d'administration : port lu dans la configuration, jeton relu à chaque appel dans le dossier
/// de données (il est créé au premier démarrage du serveur).
/// </summary>
internal sealed class EdgeAdminClient(EdgePaths paths, HttpMessageHandler? handler = null) : IEdgeAdminClient, IDisposable
{
    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(3) })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    public void Dispose() => _http.Dispose();

    public Task<EdgeStatus> GetStatusAsync(CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, "status", null, AdminJsonContext.Default.EdgeStatus, cancellationToken);

    public Task<EnrollmentInvitation> CreateInvitationAsync(string? groupId, CancellationToken cancellationToken)
    {
        var body = groupId is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["groupId"] = groupId };
        return SendAsync(HttpMethod.Post, "invitations", JsonContent.Create(body, AdminJsonContext.Default.DictionaryStringString), AdminJsonContext.Default.EnrollmentInvitation, cancellationToken);
    }

    public Task<IReadOnlyList<InstallationSummary>> GetInstallationsAsync(CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, "installations", null, AdminJsonContext.Default.IReadOnlyListInstallationSummary, cancellationToken);

    public Task<InstallationDetail> GetInstallationAsync(string installationId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, $"installations/{Uri.EscapeDataString(installationId)}", null, AdminJsonContext.Default.InstallationDetail, cancellationToken);

    public Task<RevocationReceipt> RevokeAsync(string installationId, string reason, CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Post,
            $"installations/{Uri.EscapeDataString(installationId)}/revocations",
            JsonContent.Create(new Dictionary<string, string> { ["reason"] = reason }, AdminJsonContext.Default.DictionaryStringString),
            AdminJsonContext.Default.RevocationReceipt,
            cancellationToken);

    public async Task<IReadOnlyList<IncidentItem>> GetIncidentsAsync(bool activeOnly, string? assetId, CancellationToken cancellationToken)
    {
        var filters = new List<string> { "limit=200" };
        if (activeOnly)
        {
            filters.Add("active=true");
        }

        if (assetId is not null)
        {
            filters.Add("assetId=" + Uri.EscapeDataString(assetId));
        }

        var basePath = "incidents?" + string.Join('&', filters);
        var items = new List<IncidentItem>();
        string? cursor = null;
        for (var page = 0; page < MaxSeriesPages; page++)
        {
            var path = cursor is null ? basePath : $"{basePath}&cursor={Uri.EscapeDataString(cursor)}";
            var result = await SendAsync(HttpMethod.Get, path, null, AdminJsonContext.Default.IncidentPage, cancellationToken).ConfigureAwait(false);
            items.AddRange(result.Items);
            cursor = result.NextCursor;
            if (cursor is null)
            {
                break;
            }
        }

        return items;
    }

    public Task<IncidentDetail> GetIncidentAsync(string incidentId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, $"incidents/{Uri.EscapeDataString(incidentId)}", null, AdminJsonContext.Default.IncidentDetail, cancellationToken);

    public Task<IncidentItem> ChangeIncidentAsync(string incidentId, long revision, string action, string? comment, CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Post,
            $"incidents/{Uri.EscapeDataString(incidentId)}/transitions",
            JsonContent.Create(new IncidentTransitionRequest(action, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()), AdminJsonContext.Default.IncidentTransitionRequest),
            AdminJsonContext.Default.IncidentItem,
            cancellationToken,
            ifMatch: string.Create(CultureInfo.InvariantCulture, $"\"{revision}\""));

    public async Task<IReadOnlyList<RuleItem>> GetRulesAsync(CancellationToken cancellationToken) =>
        (await SendAsync(HttpMethod.Get, "rules", null, AdminJsonContext.Default.RuleList, cancellationToken).ConfigureAwait(false)).Items;

    public Task<RuleItem> UpdateRuleAsync(string code, RuleUpdateRequest update, CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Put,
            $"rules/{Uri.EscapeDataString(code)}",
            JsonContent.Create(update, AdminJsonContext.Default.RuleUpdateRequest),
            AdminJsonContext.Default.RuleItem,
            cancellationToken);

    /// <summary>Garde-fou : 100 pages de 200 points au plus par lecture.</summary>
    internal const int MaxSeriesPages = 100;

    public async Task<IReadOnlyList<SeriesPoint>> GetSeriesAsync(string assetId, string metric, DateTimeOffset start, DateTimeOffset end, CancellationToken cancellationToken)
    {
        var points = new List<SeriesPoint>();
        var basePath = string.Create(
            CultureInfo.InvariantCulture,
            $"assets/{Uri.EscapeDataString(assetId)}/series?metric={Uri.EscapeDataString(metric)}&start={Instant(start)}&end={Instant(end)}&limit=200");
        string? cursor = null;
        for (var page = 0; page < MaxSeriesPages; page++)
        {
            var path = cursor is null ? basePath : $"{basePath}&cursor={Uri.EscapeDataString(cursor)}";
            var result = await SendAsync(HttpMethod.Get, path, null, AdminJsonContext.Default.SeriesPointPage, cancellationToken).ConfigureAwait(false);
            points.AddRange(result.Items);
            cursor = result.NextCursor;
            if (cursor is null)
            {
                return points;
            }
        }

        throw new EdgeAdminException("Trop de points pour cette période : choisissez une période plus courte.");
    }

    private static string Instant(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent? content, JsonTypeInfo<T> type, CancellationToken cancellationToken, string? ifMatch = null)
    {
        var (port, token) = ReadAccess();
        using var request = new HttpRequestMessage(method, new Uri($"http://127.0.0.1:{port}/admin/v1/{path}")) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception) when (exception.InnerException is SocketException || exception.HttpRequestError == HttpRequestError.ConnectionError)
        {
            throw new EdgeAdminException("Le serveur ne répond pas : il est arrêté ou en cours de démarrage.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EdgeAdminException("Le serveur n'a pas répondu à temps.");
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                try
                {
                    return await response.Content.ReadFromJsonAsync(type, cancellationToken).ConfigureAwait(false)
                        ?? throw new EdgeAdminException("Réponse vide du serveur.");
                }
                catch (JsonException)
                {
                    throw new EdgeAdminException("Réponse du serveur illisible : versions du gestionnaire et du serveur différentes ?");
                }
            }

            ProblemBody? problem = null;
            try
            {
                problem = await response.Content.ReadFromJsonAsync(AdminJsonContext.Default.ProblemBody, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException)
            {
                // Corps non conforme : message générique ci-dessous.
            }

            var message = response.StatusCode == HttpStatusCode.Unauthorized
                ? "Jeton d'administration refusé : redémarrez le service."
                : $"{problem?.Title ?? "Refus du serveur"}{(problem?.Detail is { } detail ? " : " + detail : string.Empty)} (HTTP {(int)response.StatusCode}).";
            throw new EdgeAdminException(message, problem?.Code);
        }
    }

    private (int Port, string Token) ReadAccess()
    {
        EdgeConfig? config;
        try
        {
            config = EdgeConfigStore.Load(paths);
        }
        catch (InvalidDataException exception)
        {
            throw new EdgeAdminException(exception.Message);
        }

        if (config is null)
        {
            throw new EdgeAdminException("Serveur non configuré : utilisez l'écran Configuration.");
        }

        if (!File.Exists(paths.AdminTokenFile))
        {
            throw new EdgeAdminException("Jeton d'administration absent : le serveur n'a pas encore démarré.");
        }

        return (config.AdminEndpoint.Port, File.ReadAllText(paths.AdminTokenFile).Trim());
    }
}
