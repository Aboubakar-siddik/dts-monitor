using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DtsMonitor.Server.Common;

namespace DtsMonitor.ServerManager.Desktop.Services;

/// <summary>API d'administration locale du serveur (127.0.0.1, jeton).</summary>
internal interface IEdgeAdminClient
{
    /// <summary>
    /// Organisation visée par les appels suivants (en-tête X-Organization-Id) ; <see langword="null"/> = organisation
    /// principale du serveur.
    /// </summary>
    string? OrganizationId { get; set; }

    Task<EdgeStatus> GetStatusAsync(CancellationToken cancellationToken);

    Task<EnrollmentInvitation> CreateInvitationAsync(string? groupId, string? assetId, CancellationToken cancellationToken);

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

    /// <summary>Organisations du serveur (lot 5.5).</summary>
    Task<IReadOnlyList<OrganizationItem>> GetOrganizationsAsync(CancellationToken cancellationToken);

    Task<OrganizationItem> CreateOrganizationAsync(string name, CancellationToken cancellationToken);

    Task<OrganizationItem> RenameOrganizationAsync(string id, long revision, string name, CancellationToken cancellationToken);

    /// <summary>Sites et groupes de l'organisation visée.</summary>
    Task<IReadOnlyList<LocationItem>> GetLocationsAsync(bool includeArchived, CancellationToken cancellationToken);

    Task<LocationItem> CreateSiteAsync(SiteInput input, CancellationToken cancellationToken);

    Task<LocationItem> UpdateSiteAsync(string id, long revision, SiteInput input, CancellationToken cancellationToken);

    Task<LocationItem> CreateGroupAsync(GroupInput input, CancellationToken cancellationToken);

    Task<LocationItem> UpdateGroupAsync(string id, long revision, GroupInput input, CancellationToken cancellationToken);

    /// <summary>Archive (ou restaure) une organisation, un site ou un groupe (« organizations », « sites », « groups »).</summary>
    Task<long> SetArchivedAsync(string resource, string id, long revision, bool archived, CancellationToken cancellationToken);

    /// <summary>Supprime une organisation, un site ou un groupe jamais utilisé.</summary>
    Task DeleteAsync(string resource, string id, long revision, CancellationToken cancellationToken);

    /// <summary>Postes de l'organisation visée, toutes pages lues.</summary>
    Task<IReadOnlyList<AssetItem>> GetAssetsAsync(AssetQuery query, CancellationToken cancellationToken);

    Task<AssetItem> GetAssetAsync(string assetId, CancellationToken cancellationToken);

    Task<AssetItem> CreateAssetAsync(AssetInput input, CancellationToken cancellationToken);

    Task<AssetItem> UpdateAssetAsync(string assetId, long revision, AssetUpdate update, CancellationToken cancellationToken);

    Task<AssetItem> ChangeLifecycleAsync(string assetId, long revision, LifecycleChange change, CancellationToken cancellationToken);

    Task<AssetItem> AssignAsync(string assetId, long revision, AssignmentInput input, CancellationToken cancellationToken);

    Task<IReadOnlyList<AssignmentItem>> GetAssignmentsAsync(string assetId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AssetEventItem>> GetAssetEventsAsync(string assetId, CancellationToken cancellationToken);

    /// <summary>Étiquette QR en cours ; <see langword="null"/> si aucune n'a été émise.</summary>
    Task<LabelItem?> GetLabelAsync(string assetId, CancellationToken cancellationToken);

    /// <summary>Émet une étiquette (remplace et révoque l'étiquette en cours).</summary>
    Task<LabelItem> IssueLabelAsync(string assetId, CancellationToken cancellationToken);

    /// <summary>Résout une référence scannée sur tout le serveur.</summary>
    Task<LabelResolution> LookupLabelAsync(string reference, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> GetTagsAsync(CancellationToken cancellationToken);

    /// <summary>Agents inconnus (tentatives refusées), du plus récent au plus ancien.</summary>
    Task<IReadOnlyList<RefusalItem>> GetRefusalsAsync(CancellationToken cancellationToken);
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

    public string? OrganizationId { get; set; }

    public Task<EdgeStatus> GetStatusAsync(CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, "status", null, AdminJsonContext.Default.EdgeStatus, cancellationToken);

    public Task<EnrollmentInvitation> CreateInvitationAsync(string? groupId, string? assetId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "invitations", JsonContent.Create(new InvitationRequest(groupId, assetId), AdminJsonContext.Default.InvitationRequest), AdminJsonContext.Default.EnrollmentInvitation, cancellationToken);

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

    public async Task<IReadOnlyList<OrganizationItem>> GetOrganizationsAsync(CancellationToken cancellationToken) =>
        (await SendAsync(HttpMethod.Get, "organizations", null, AdminJsonContext.Default.OrganizationPage, cancellationToken, scoped: false).ConfigureAwait(false)).Items;

    public Task<OrganizationItem> CreateOrganizationAsync(string name, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "organizations", JsonContent.Create(new OrganizationInput(name), AdminJsonContext.Default.OrganizationInput), AdminJsonContext.Default.OrganizationItem, cancellationToken, scoped: false);

    public Task<OrganizationItem> RenameOrganizationAsync(string id, long revision, string name, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"organizations/{Uri.EscapeDataString(id)}", JsonContent.Create(new OrganizationInput(name), AdminJsonContext.Default.OrganizationInput), AdminJsonContext.Default.OrganizationItem, cancellationToken, Revision(revision), scoped: false);

    public async Task<IReadOnlyList<LocationItem>> GetLocationsAsync(bool includeArchived, CancellationToken cancellationToken) =>
        (await SendAsync(HttpMethod.Get, includeArchived ? "locations?includeArchived=true" : "locations", null, AdminJsonContext.Default.LocationPage, cancellationToken).ConfigureAwait(false)).Items;

    public Task<LocationItem> CreateSiteAsync(SiteInput input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "sites", JsonContent.Create(input, AdminJsonContext.Default.SiteInput), AdminJsonContext.Default.LocationItem, cancellationToken);

    public Task<LocationItem> UpdateSiteAsync(string id, long revision, SiteInput input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"sites/{Uri.EscapeDataString(id)}", JsonContent.Create(input, AdminJsonContext.Default.SiteInput), AdminJsonContext.Default.LocationItem, cancellationToken, Revision(revision));

    public Task<LocationItem> CreateGroupAsync(GroupInput input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "groups", JsonContent.Create(input, AdminJsonContext.Default.GroupInput), AdminJsonContext.Default.LocationItem, cancellationToken);

    public Task<LocationItem> UpdateGroupAsync(string id, long revision, GroupInput input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"groups/{Uri.EscapeDataString(id)}", JsonContent.Create(input, AdminJsonContext.Default.GroupInput), AdminJsonContext.Default.LocationItem, cancellationToken, Revision(revision));

    public async Task<long> SetArchivedAsync(string resource, string id, long revision, bool archived, CancellationToken cancellationToken)
    {
        var path = $"{Resource(resource)}/{Uri.EscapeDataString(id)}/{(archived ? "archive" : "restore")}";
        if (resource == "organizations")
        {
            return (await SendAsync(HttpMethod.Post, path, null, AdminJsonContext.Default.OrganizationItem, cancellationToken, Revision(revision), scoped: false).ConfigureAwait(false)).Revision;
        }

        return (await SendAsync(HttpMethod.Post, path, null, AdminJsonContext.Default.LocationItem, cancellationToken, Revision(revision)).ConfigureAwait(false)).Revision;
    }

    public Task DeleteAsync(string resource, string id, long revision, CancellationToken cancellationToken) =>
        SendAsync<object>(HttpMethod.Delete, $"{Resource(resource)}/{Uri.EscapeDataString(id)}", null, null, cancellationToken, Revision(revision), scoped: resource != "organizations");

    public async Task<IReadOnlyList<AssetItem>> GetAssetsAsync(AssetQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var filters = new List<string> { "limit=200" };
        void Add(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                filters.Add($"{name}={Uri.EscapeDataString(value.Trim())}");
            }
        }

        Add("q", query.Search);
        Add("siteId", query.SiteId);
        Add("groupId", query.GroupId);
        Add("tag", query.Tag);
        Add("lifecycle", query.Lifecycle);
        if (query.IncludeRetired)
        {
            filters.Add("includeRetired=true");
        }

        var basePath = "assets?" + string.Join('&', filters);
        var items = new List<AssetItem>();
        string? cursor = null;
        for (var page = 0; page < MaxSeriesPages; page++)
        {
            var path = cursor is null ? basePath : $"{basePath}&cursor={Uri.EscapeDataString(cursor)}";
            var result = await SendAsync(HttpMethod.Get, path, null, AdminJsonContext.Default.AssetPage, cancellationToken).ConfigureAwait(false);
            items.AddRange(result.Items);
            cursor = result.NextCursor;
            if (cursor is null)
            {
                break;
            }
        }

        return items;
    }

    public Task<AssetItem> GetAssetAsync(string assetId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, $"assets/{Uri.EscapeDataString(assetId)}", null, AdminJsonContext.Default.AssetItem, cancellationToken);

    public Task<AssetItem> CreateAssetAsync(AssetInput input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "assets", JsonContent.Create(input, AdminJsonContext.Default.AssetInput), AdminJsonContext.Default.AssetItem, cancellationToken);

    public Task<AssetItem> UpdateAssetAsync(string assetId, long revision, AssetUpdate update, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Put, $"assets/{Uri.EscapeDataString(assetId)}", JsonContent.Create(update, AdminJsonContext.Default.AssetUpdate), AdminJsonContext.Default.AssetItem, cancellationToken, Revision(revision));

    public Task<AssetItem> ChangeLifecycleAsync(string assetId, long revision, LifecycleChange change, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"assets/{Uri.EscapeDataString(assetId)}/lifecycle", JsonContent.Create(change, AdminJsonContext.Default.LifecycleChange), AdminJsonContext.Default.AssetItem, cancellationToken, Revision(revision));

    public Task<AssetItem> AssignAsync(string assetId, long revision, AssignmentInput input, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"assets/{Uri.EscapeDataString(assetId)}/assignments", JsonContent.Create(input, AdminJsonContext.Default.AssignmentInput), AdminJsonContext.Default.AssetItem, cancellationToken, Revision(revision));

    public async Task<IReadOnlyList<AssignmentItem>> GetAssignmentsAsync(string assetId, CancellationToken cancellationToken) =>
        (await SendAsync(HttpMethod.Get, $"assets/{Uri.EscapeDataString(assetId)}/assignments", null, AdminJsonContext.Default.AssignmentPage, cancellationToken).ConfigureAwait(false)).Items;

    public async Task<IReadOnlyList<AssetEventItem>> GetAssetEventsAsync(string assetId, CancellationToken cancellationToken) =>
        (await SendAsync(HttpMethod.Get, $"assets/{Uri.EscapeDataString(assetId)}/events", null, AdminJsonContext.Default.AssetEventPage, cancellationToken).ConfigureAwait(false)).Items;

    public async Task<LabelItem?> GetLabelAsync(string assetId, CancellationToken cancellationToken)
    {
        try
        {
            return await SendAsync(HttpMethod.Get, $"assets/{Uri.EscapeDataString(assetId)}/labels", null, AdminJsonContext.Default.LabelItem, cancellationToken).ConfigureAwait(false);
        }
        catch (EdgeAdminException failure) when (failure.Code == "LABEL_NONE")
        {
            return null;
        }
    }

    public Task<LabelItem> IssueLabelAsync(string assetId, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, $"assets/{Uri.EscapeDataString(assetId)}/labels", null, AdminJsonContext.Default.LabelItem, cancellationToken);

    public Task<LabelResolution> LookupLabelAsync(string reference, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, "labels/lookup", JsonContent.Create(new LabelLookup(reference), AdminJsonContext.Default.LabelLookup), AdminJsonContext.Default.LabelResolution, cancellationToken, scoped: false);

    public async Task<IReadOnlyList<string>> GetTagsAsync(CancellationToken cancellationToken) =>
        (await SendAsync(HttpMethod.Get, "tags", null, AdminJsonContext.Default.TagList, cancellationToken).ConfigureAwait(false)).Items;

    public async Task<IReadOnlyList<RefusalItem>> GetRefusalsAsync(CancellationToken cancellationToken) =>
        (await SendAsync(HttpMethod.Get, "refusals?limit=200", null, AdminJsonContext.Default.RefusalPage, cancellationToken, scoped: false).ConfigureAwait(false)).Items;

    private static string Revision(long revision) => string.Create(CultureInfo.InvariantCulture, $"\"{revision}\"");

    private static string Resource(string resource) => resource switch
    {
        "organizations" or "sites" or "groups" => resource,
        _ => throw new ArgumentOutOfRangeException(nameof(resource), resource, "Ressource inconnue."),
    };

    private static string Instant(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent? content, JsonTypeInfo<T>? type, CancellationToken cancellationToken, string? ifMatch = null, bool scoped = true)
    {
        var (port, token) = ReadAccess();
        using var request = new HttpRequestMessage(method, new Uri($"http://127.0.0.1:{port}/admin/v1/{path}")) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (scoped && OrganizationId is { Length: > 0 } organization)
        {
            request.Headers.TryAddWithoutValidation("X-Organization-Id", organization);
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
                if (type is null)
                {
                    return default!;
                }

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
