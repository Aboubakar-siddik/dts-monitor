using Microsoft.Extensions.Time.Testing;
using DtsMonitor.ServerManager.Desktop.Printing;
using DtsMonitor.ServerManager.Desktop.Services;
using DtsMonitor.ServerManager.Desktop.ViewModels;

namespace DtsMonitor.ServerManager.Desktop.Tests;

/// <summary>Écrans du lot 5.5 : organisation courante, Parc, postes du parc, fiche, enrôlement ciblé, agents inconnus.</summary>
public sealed class ParcTests
{
    private readonly FakeTimeProvider _time = new(Samples.Now);
    private readonly FakeAdmin _admin = new();

    [Fact]
    public async Task L_organisation_courante_est_transmise_au_client_et_signale_les_changements_de_l_utilisateur()
    {
        _admin.Organizations.Add(new OrganizationItem("o-2", "DTS SARL", "active", 3, 4));
        _admin.Organizations.Add(new OrganizationItem("o-3", "Ancien client", "archived", 0, 2));
        var context = new OrganizationContext(_admin);
        var changes = 0;
        context.Changed += (_, _) => changes++;

        await context.RefreshAsync("o-2");

        Assert.Equal("o-2", context.CurrentId);
        Assert.Equal("o-2", _admin.OrganizationId);
        Assert.Equal(0, changes);
        Assert.Equal("Ancien client (archivée)", context.Items[2].Label);

        context.Selected = context.Items[2];
        Assert.Equal(1, changes);
        Assert.Equal("o-3", _admin.OrganizationId);
        Assert.True(context.IsArchived);

        await context.RefreshAsync();
        Assert.Equal("o-3", context.CurrentId);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task Le_parc_presente_les_sites_puis_leurs_groupes_et_cree_un_site_avec_prefixe_en_majuscules()
    {
        var parc = new ParcViewModel(_admin, new OrganizationContext(_admin));
        await parc.RefreshAsync();

        Assert.Equal(["Site principal", "Postes", "Agence Garoua", "Comptabilité"], parc.Rows.Select(row => row.Name));
        Assert.Equal("DTS · 2 poste(s)", parc.Rows[0].Detail);
        Assert.Equal("2 site(s), 2 groupe(s)", parc.Summary);
        Assert.Equal("Active · 2 site(s) actif(s)", parc.OrganizationStatus);

        parc.Selected = parc.Rows[0];
        Assert.True(parc.IsEditingSite);
        Assert.True(parc.PrefixLocked);
        Assert.False(parc.CanEditPrefix);

        parc.NewSiteCommand.Execute(null);
        Assert.Equal("Nouveau site", parc.EditorTitle);
        Assert.False(parc.CanArchiveOrDelete);
        parc.EditName = "Agence Maroua";
        parc.EditPrefix = "mar";
        parc.EditTimeZone = "Africa/Douala";
        parc.EditLatitude = "10,59";
        parc.EditLongitude = "14.31";
        await parc.SaveCommand.ExecuteAsync(null);

        var write = _admin.ParcWrites.Single(item => item.Kind == "createSite");
        Assert.Equal(new SiteInput("Agence Maroua", "MAR", "Africa/Douala", 10.59, 14.31), write.Body);
        Assert.Equal("Agence Maroua", parc.Selected?.Name);
        Assert.Contains("enregistré", parc.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Le_parc_cree_un_groupe_dans_le_site_choisi_archive_avec_la_revision_et_explique_les_refus()
    {
        var parc = new ParcViewModel(_admin, new OrganizationContext(_admin));
        await parc.RefreshAsync();
        parc.Selected = parc.Rows.Single(row => row.Name == "Agence Garoua");

        parc.NewGroupCommand.Execute(null);
        Assert.Equal("site-2", parc.EditSiteId);
        parc.EditName = "Informatique";
        await parc.SaveCommand.ExecuteAsync(null);
        Assert.Equal(new GroupInput("Informatique", "site-2"), _admin.ParcWrites.Single(item => item.Kind == "createGroup").Body);

        parc.Selected = parc.Rows.Single(row => row.Name == "Comptabilité");
        await parc.ArchiveCommand.ExecuteAsync(null);
        Assert.Contains(_admin.ParcWrites, item => item.Kind == "archive" && item.Id == "g-2" && item.Revision == 2);
        Assert.DoesNotContain(parc.Rows, row => row.Name == "Comptabilité");
        parc.ShowArchived = true;
        await parc.RefreshAsync();
        Assert.True(parc.Rows.Single(row => row.Name == "Comptabilité").IsArchived);

        parc.Selected = parc.Rows.Single(row => row.Name == "Postes");
        _admin.ParcFailure = new EdgeAdminException("Groupe non vide", "GROUP_NOT_EMPTY");
        await parc.ArchiveCommand.ExecuteAsync(null);
        Assert.StartsWith("Ce groupe contient encore des postes", parc.Message, StringComparison.Ordinal);

        parc.Selected = parc.Rows.Single(row => row.Name == "Agence Garoua");
        parc.EditLatitude = "200";
        await parc.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("Coordonnées invalides", parc.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Le_parc_cree_une_organisation_et_la_selectionne()
    {
        var context = new OrganizationContext(_admin);
        var parc = new ParcViewModel(_admin, context);
        await parc.RefreshAsync();

        parc.NewOrganizationName = "DTS SARL";
        await parc.CreateOrganizationCommand.ExecuteAsync(null);

        Assert.Equal("DTS SARL", context.Selected?.Name);
        Assert.Equal("o-2", _admin.OrganizationId);
        Assert.Empty(parc.NewOrganizationName);
        Assert.Contains("créée", parc.Message, StringComparison.Ordinal);

        parc.NewOrganizationName = "   ";
        await parc.CreateOrganizationCommand.ExecuteAsync(null);
        Assert.StartsWith("Saisissez le nom", parc.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_liste_des_postes_inclut_les_postes_sans_agent_et_transmet_recherche_et_filtres()
    {
        _admin.ManualAssets.Add(new AssetItem("m-1", "GAR-PC-0003", "Imprimante accueil", 1, "notEnrolled", "normal", false, "inStock", ["accueil"], "g-2"));
        var devices = new DevicesViewModel(_admin, _time);

        await devices.RefreshAsync();

        var manual = devices.Items.Single(row => row.AssetId == "m-1");
        Assert.Equal(("Sans agent", "Agence Garoua › Comptabilité", "En stock", "accueil", "jamais (sans agent)"), (manual.StateLabel, manual.Group, manual.LifecycleLabel, manual.Tags, manual.LastSeen));
        Assert.Equal("Site principal › Postes", devices.Items[0].Group);
        Assert.Equal(["accueil"], devices.TagFilters.Skip(1).Select(choice => choice.Label));

        devices.TagFilter = "accueil";
        await devices.RefreshAsync();
        Assert.Equal(["m-1"], devices.Items.Select(row => row.AssetId));
        Assert.Equal("accueil", _admin.AssetQueries[^1].Tag);

        devices.LifecycleFilter = "retired";
        await devices.RefreshAsync();
        Assert.True(_admin.AssetQueries[^1].IncludeRetired);
        Assert.Equal("Aucun poste ne correspond à la recherche.", devices.Summary);
    }

    [Fact]
    public async Task La_fiche_d_un_poste_sans_agent_n_a_que_la_partie_parc()
    {
        _admin.ManualAssets.Add(new AssetItem("m-1", "GAR-PC-0003", "Imprimante accueil", 1, "notEnrolled", "normal", false, "inStock", [], "g-2", Serial: "SN-1"));
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();

        await devices.LoadDetailAsync("m-1");

        Assert.Null(devices.Detail);
        var parc = devices.Parc!;
        Assert.Equal("GAR-PC-0003 — Imprimante accueil", parc.Title);
        Assert.False(parc.HasAgent);
        Assert.Contains(parc.Identity, line => line.Label == "Emplacement" && line.Value == "Agence Garoua › Comptabilité");
        Assert.Contains(parc.Identity, line => line.Label == "Numéro de série" && line.Value == "SN-1");

        await devices.LoadDetailAsync("i-1");
        Assert.NotNull(devices.Detail);
        Assert.True(devices.Parc!.HasAgent);
    }

    [Fact]
    public async Task La_fiche_renomme_deplace_et_change_le_cycle_de_vie_avec_la_revision_connue()
    {
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();
        var parc = devices.Parc!;

        parc.EditName = "PC-COMPTA-01";
        parc.EditTags = "Portable, comptabilité,";
        await parc.SaveCommand.ExecuteAsync(null);
        var update = (AssetUpdate)_admin.ParcWrites.Single(item => item.Kind == "updateAsset").Body!;
        Assert.Equal(("PC-COMPTA-01", "Portable|comptabilité", (string?)null), (update.Name, string.Join('|', update.Tags), update.Serial));
        Assert.Equal(1, _admin.ParcWrites.Single(item => item.Kind == "updateAsset").Revision);
        Assert.Equal(2, parc.Asset.Revision);
        Assert.Contains("numéro de parc ne change pas", parc.Message, StringComparison.Ordinal);

        Assert.False(parc.MoveCommand.CanExecute(null));
        parc.SelectedGroupId = "g-2";
        parc.EditResponsible = "Awa Bello";
        parc.MoveReason = "Mutation";
        Assert.True(parc.MoveCommand.CanExecute(null));
        await parc.MoveCommand.ExecuteAsync(null);
        Assert.Equal(new AssignmentInput("g-2", "Mutation", "Awa Bello"), _admin.ParcWrites.Single(item => item.Kind == "assign").Body);
        Assert.Contains(parc.History, line => line.Value.StartsWith("Affecté à Agence Garoua › Comptabilité, responsable Awa Bello — Mutation", StringComparison.Ordinal));

        parc.SelectedLifecycle = "maintenance";
        parc.LifecycleReason = "Disque";
        parc.MaintenanceUntil = "31/12/2026 18:00";
        await parc.ApplyLifecycleCommand.ExecuteAsync(null);
        var change = (LifecycleChange)_admin.ParcWrites.Single(item => item.Kind == "lifecycle").Body!;
        Assert.Equal(("maintenance", "Disque"), (change.Lifecycle, change.Reason));
        Assert.Matches("^2026-12-31T\\d{2}:00:00Z$", change.MaintenanceUntil);
        Assert.Contains(parc.Identity, line => line.Label == "Cycle de vie" && line.Value.StartsWith("En maintenance jusqu'au 31/12/2026", StringComparison.Ordinal));

        parc.SelectedLifecycle = "retired";
        parc.LifecycleReason = "Hors service";
        Assert.False(parc.ApplyLifecycleCommand.CanExecute(null));
        parc.ConfirmRetire = true;
        Assert.True(parc.ApplyLifecycleCommand.CanExecute(null));
    }

    [Fact]
    public async Task Un_conflit_de_version_relit_la_fiche_sans_ecraser_la_modification_concurrente()
    {
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();
        var parc = devices.Parc!;
        var stale = parc.Asset;
        _admin.AssetStates[stale.Id] = stale with { Name = "Renommé ailleurs", Revision = 5 };

        parc.EditName = "Mon nom";
        await parc.SaveCommand.ExecuteAsync(null);

        Assert.DoesNotContain(_admin.ParcWrites, item => item.Kind == "updateAsset");
        Assert.Equal(5, parc.Asset.Revision);
        Assert.Equal("Renommé ailleurs", parc.Asset.Name);
        Assert.StartsWith("Cet élément a été modifié entre-temps", parc.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task L_etiquette_QR_s_emet_puis_se_remplace_et_une_ancienne_reference_est_expliquee()
    {
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();
        var parc = devices.Parc!;
        Assert.Equal("Émettre l'étiquette QR", parc.IssueLabelText);

        await parc.IssueLabelCommand.ExecuteAsync(null);
        var first = parc.Label!.Reference;
        Assert.StartsWith("Étiquette émise", parc.Message, StringComparison.Ordinal);
        await devices.RefreshAsync();
        Assert.Equal("Remplacer l'étiquette (perdue ou abîmée)", devices.Parc!.IssueLabelText);

        await devices.Parc.IssueLabelCommand.ExecuteAsync(null);
        Assert.Contains("l'ancienne est annulée", devices.Parc.Message, StringComparison.Ordinal);

        devices.Search = first;
        await devices.RefreshAsync();
        Assert.Empty(devices.Items);
        Assert.StartsWith("Cette étiquette a été remplacée", devices.Message, StringComparison.Ordinal);
        Assert.Contains("DTS-PC-0001", devices.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_poste_sans_agent_s_enregistre_depuis_l_ecran_Postes()
    {
        var devices = new DevicesViewModel(_admin, _time);
        await devices.RefreshAsync();

        devices.BeginCreateCommand.Execute(null);
        Assert.True(devices.IsCreatingAsset);
        Assert.NotNull(devices.NewGroupId);
        devices.NewName = "PC accueil";
        devices.NewGroupId = "g-2";
        devices.NewTags = "accueil, prêt";
        await devices.CreateCommand.ExecuteAsync(null);

        var input = (AssetInput)_admin.ParcWrites.Single(item => item.Kind == "createAsset").Body!;
        Assert.Equal(("PC accueil", "g-2", "inStock"), (input.Name, input.GroupId, input.Lifecycle));
        Assert.Equal(["accueil", "prêt"], input.Tags);
        Assert.False(devices.IsCreatingAsset);
        Assert.Equal("m-1", devices.Selected?.AssetId);
        Assert.Equal("Poste GAR-PC-0001 enregistré sans agent.", devices.Message);
    }

    [Fact]
    public async Task L_enrolement_vise_un_groupe_ou_un_poste_existant()
    {
        _admin.ManualAssets.Add(new AssetItem("m-1", "GAR-PC-0003", "PC accueil", 1, "notEnrolled", "normal", false, "inStock", [], "g-2"));
        var enroll = new EnrollViewModel(_admin, new FakeClipboard(), _time);

        await enroll.RefreshAsync();
        Assert.Equal(["Agence Garoua › Comptabilité", "Site principal › Postes"], enroll.Groups.Select(choice => choice.Label));
        Assert.Equal(["GAR-PC-0003 — PC accueil"], enroll.EligibleAssets.Select(choice => choice.Label));

        enroll.SelectedGroupId = "g-2";
        await enroll.CreateCodeCommand.ExecuteAsync(null);
        Assert.Equal(("g-2", (string?)null), _admin.InvitationRequests[^1]);

        enroll.ForExistingAsset = true;
        await enroll.CreateCodeCommand.ExecuteAsync(null);
        Assert.StartsWith("Choisissez le poste", enroll.Message, StringComparison.Ordinal);
        enroll.SelectedAssetId = "m-1";
        await enroll.CreateCodeCommand.ExecuteAsync(null);
        Assert.Equal(("g-2", "m-1"), _admin.InvitationRequests[^1]);
    }

    [Fact]
    public async Task Les_agents_inconnus_sont_libelles_en_francais_sans_secret()
    {
        var refusals = new RefusalsViewModel(_admin, _time);
        var requested = false;
        refusals.EnrollRequested += (_, _) => requested = true;

        await refusals.RefreshAsync();

        Assert.Equal(2, refusals.Items.Count);
        Assert.Equal("Enrôlement refusé — code d'enrôlement expiré", refusals.Items[0].Title);
        Assert.Equal(("3 tentatives", "il y a 5 min"), (refusals.Items[0].Count, refusals.Items[0].LastSeen));
        Assert.StartsWith("Adresse 192.168.1.51 · DESKTOP-OLD", refusals.Items[1].Detail, StringComparison.Ordinal);
        Assert.Contains("n'admet jamais", refusals.Summary, StringComparison.Ordinal);
        refusals.EnrollCommand.Execute(null);
        Assert.True(requested);
    }

    [Fact]
    public async Task L_impression_emet_les_etiquettes_manquantes_ignore_les_postes_reformes_et_ouvre_l_apercu()
    {
        var printer = new FakeLabelPrinter();
        _admin.ManualAssets.Add(new AssetItem("m-1", "GAR-PC-0009", "Ancien PC", 1, "notEnrolled", "normal", false, "retired", [], null));
        var devices = new DevicesViewModel(_admin, _time, printer);
        devices.LifecycleFilter = "retired";
        devices.LifecycleFilter = null;
        await devices.RefreshAsync();
        await devices.Parc!.IssueLabelCommand.ExecuteAsync(null);
        var existing = devices.Parc.Label!.Reference;

        devices.FirstSlot = "20";
        await devices.PrintListCommand.ExecuteAsync(null);

        var (labels, layout, slot) = Assert.Single(printer.Previews);
        Assert.Equal((LabelLayout.SheetA4x21, 20), (layout, slot));
        Assert.Equal(["DTS-PC-0001", "DTS-PC-0002"], labels.Select(label => label.AssetNumber));
        Assert.Equal(existing, labels[0].Reference);
        Assert.Equal("2 étiquette(s) prête(s) à imprimer, dont 1 émise(s) à l'instant.", devices.Message);

        devices.PrintLayout = "single";
        devices.Parc!.PrintCommand.Execute(null);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal((LabelLayout.SinglePerPage, 1, 1), (printer.Previews[^1].Layout, printer.Previews[^1].FirstSlot, printer.Previews[^1].Labels.Count));

        devices.PrintLayout = "sheet";
        devices.FirstSlot = "22";
        await devices.PrintSelectedCommand.ExecuteAsync(null);
        Assert.StartsWith("Case de départ", devices.Message, StringComparison.Ordinal);
        Assert.Equal(2, printer.Previews.Count);
    }

    [Fact]
    public void Le_QR_d_une_reference_a_sa_zone_de_silence_et_ses_reperes_de_position()
    {
        var matrix = QrMatrix.Encode("DTSM-7K3QX9W2P14M0ABC");
        var size = matrix.GetLength(0);
        Assert.True(size >= 29 && size % 2 == 1, $"taille {size}");
        for (var index = 0; index < size; index++)
        {
            Assert.False(matrix[0, index]);
            Assert.False(matrix[index, 0]);
        }

        for (var index = 4; index < 11; index++)
        {
            Assert.True(matrix[4, index]);
            Assert.True(matrix[index, 4]);
            Assert.True(matrix[4, size - 1 - index]);
        }
    }

    [Fact]
    public void L_historique_du_poste_est_libelle_en_francais()
    {
        var detail = new Dictionary<string, string> { ["from"] = "DESKTOP-1", ["to"] = "PC-COMPTA-01" };
        Assert.Equal("Renommé de « DESKTOP-1 » en « PC-COMPTA-01 »", Formats.AssetEvent(new AssetEventItem("e", Samples.Now, "renamed", "localAdministrator", detail)));
        var lifecycle = new AssetEventItem("e", Samples.Now, "lifecycle", "server", new Dictionary<string, string> { ["lifecycle"] = "inService" }, "Fin de maintenance prévue atteinte");
        Assert.Equal("Cycle de vie : En service — Fin de maintenance prévue atteinte", Formats.AssetEvent(lifecycle));
        Assert.Equal("code d'enrôlement déjà utilisé", Formats.RefusalReason("codeUsed"));
        Assert.Equal("Réformé", Formats.Lifecycle("retired"));
    }
}
