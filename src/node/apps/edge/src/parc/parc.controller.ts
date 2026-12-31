import { randomUUID } from 'node:crypto';
import {
  Body,
  Controller,
  Delete,
  Get,
  Header,
  Headers,
  HttpCode,
  Inject,
  Param,
  Post,
  Put,
  Query,
  Req,
  Res,
  UseGuards,
} from '@nestjs/common';
import type { Response } from 'express';
import { requireUuid } from '../admin/admin.service';
import { Problems } from '../common/problem';
import type { ContractSchemaName } from '../contract/contract-validator';
import { AdminGuard } from '../http/guards';
import { EDGE_RUNTIME, type EdgeRequest, type EdgeRuntime } from '../runtime';
import { AssetsService, type Lifecycle } from './assets.service';
import { LabelsService } from './labels.service';
import { type GroupInput, LocationsService, type SiteInput } from './locations.service';
import { OrganizationsService } from './organizations.service';
import { RefusalsService } from './refusals';
import { expectedRevision, resolveOrganization } from './scope';

type Headed = Record<string, string | string[] | undefined>;

/**
 * Organisation du parc (lot 5.5, ADR 0016) sur l'API d'administration locale : organisations, sites et groupes,
 * postes, affectations, historique, étiquettes techniques et QR, agents inconnus. Chemins alignés sur le contrat
 * 0.6.0 (préfixe /admin/v1 au lieu de /edge/v1) ; l'organisation vient de l'en-tête X-Organization-Id (organisation
 * principale par défaut). La clé d'idempotence du contrat n'est pas exigée sur cette API locale provisoire.
 */
@Controller('admin/v1')
@UseGuards(AdminGuard)
export class ParcController {
  constructor(
    private readonly organizations: OrganizationsService,
    private readonly locations: LocationsService,
    private readonly assets: AssetsService,
    private readonly labels: LabelsService,
    private readonly refusals: RefusalsService,
    @Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime,
  ) {}

  // --- Organisations -------------------------------------------------------------------------------------------

  @Get('organizations')
  @Header('Cache-Control', 'no-store')
  listOrganizations() {
    return this.organizations.list();
  }

  @Post('organizations')
  @HttpCode(201)
  async createOrganization(
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<{ name: string }>('OrganizationInput', body);
    return tagged(response, await this.organizations.create(input.name, trace(request)));
  }

  @Put('organizations/:organizationId')
  async updateOrganization(
    @Param('organizationId') id: string,
    @Headers('if-match') ifMatch: string | undefined,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<{ name: string }>('OrganizationInput', body);
    return tagged(
      response,
      await this.organizations.rename(
        requireUuid(id),
        expectedRevision(ifMatch),
        input.name,
        trace(request),
      ),
    );
  }

  @Post('organizations/:organizationId/archive')
  @HttpCode(200)
  async archiveOrganization(
    @Param('organizationId') id: string,
    @Headers('if-match') ifMatch: string | undefined,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    return tagged(
      response,
      await this.organizations.archive(requireUuid(id), expectedRevision(ifMatch), trace(request)),
    );
  }

  @Post('organizations/:organizationId/restore')
  @HttpCode(200)
  async restoreOrganization(
    @Param('organizationId') id: string,
    @Headers('if-match') ifMatch: string | undefined,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    return tagged(
      response,
      await this.organizations.restore(requireUuid(id), expectedRevision(ifMatch), trace(request)),
    );
  }

  @Delete('organizations/:organizationId')
  @HttpCode(204)
  async deleteOrganization(
    @Param('organizationId') id: string,
    @Headers('if-match') ifMatch: string | undefined,
    @Req() request: EdgeRequest,
  ) {
    await this.organizations.remove(requireUuid(id), expectedRevision(ifMatch), trace(request));
  }

  // --- Sites et groupes ----------------------------------------------------------------------------------------

  @Get('locations')
  @Header('Cache-Control', 'no-store')
  async listLocations(
    @Headers() headers: Headed,
    @Query('includeArchived') includeArchived?: string,
  ) {
    if (
      includeArchived !== undefined &&
      includeArchived !== 'true' &&
      includeArchived !== 'false'
    ) {
      throw Problems.invalidRequest('includeArchived doit valoir true ou false.');
    }
    return this.locations.list(await this.scope(headers), includeArchived === 'true');
  }

  @Post('sites')
  @HttpCode(201)
  async createSite(
    @Headers() headers: Headed,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<SiteInput>('SiteInput', body);
    return tagged(
      response,
      await this.locations.createSite(await this.scope(headers), input, trace(request)),
    );
  }

  @Put('sites/:siteId')
  async updateSite(
    @Param('siteId') id: string,
    @Headers() headers: Headed,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<SiteInput>('SiteInput', body);
    return tagged(
      response,
      await this.locations.updateSite(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        input,
        trace(request),
      ),
    );
  }

  @Post('sites/:siteId/archive')
  @HttpCode(200)
  async archiveSite(
    @Param('siteId') id: string,
    @Headers() headers: Headed,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    return tagged(
      response,
      await this.locations.archiveSite(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        trace(request),
      ),
    );
  }

  @Post('sites/:siteId/restore')
  @HttpCode(200)
  async restoreSite(
    @Param('siteId') id: string,
    @Headers() headers: Headed,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    return tagged(
      response,
      await this.locations.restoreSite(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        trace(request),
      ),
    );
  }

  @Delete('sites/:siteId')
  @HttpCode(204)
  async deleteSite(
    @Param('siteId') id: string,
    @Headers() headers: Headed,
    @Req() request: EdgeRequest,
  ) {
    await this.locations.deleteSite(
      await this.scope(headers),
      requireUuid(id),
      expectedRevision(ifMatchOf(headers)),
      trace(request),
    );
  }

  @Post('groups')
  @HttpCode(201)
  async createGroup(
    @Headers() headers: Headed,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<GroupInput>('GroupInput', body);
    return tagged(
      response,
      await this.locations.createGroup(await this.scope(headers), lowerIds(input), trace(request)),
    );
  }

  @Put('groups/:groupId')
  async updateGroup(
    @Param('groupId') id: string,
    @Headers() headers: Headed,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<GroupInput>('GroupInput', body);
    return tagged(
      response,
      await this.locations.updateGroup(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        lowerIds(input),
        trace(request),
      ),
    );
  }

  @Post('groups/:groupId/archive')
  @HttpCode(200)
  async archiveGroup(
    @Param('groupId') id: string,
    @Headers() headers: Headed,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    return tagged(
      response,
      await this.locations.archiveGroup(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        trace(request),
      ),
    );
  }

  @Post('groups/:groupId/restore')
  @HttpCode(200)
  async restoreGroup(
    @Param('groupId') id: string,
    @Headers() headers: Headed,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    return tagged(
      response,
      await this.locations.restoreGroup(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        trace(request),
      ),
    );
  }

  @Delete('groups/:groupId')
  @HttpCode(204)
  async deleteGroup(
    @Param('groupId') id: string,
    @Headers() headers: Headed,
    @Req() request: EdgeRequest,
  ) {
    await this.locations.deleteGroup(
      await this.scope(headers),
      requireUuid(id),
      expectedRevision(ifMatchOf(headers)),
      trace(request),
    );
  }

  // --- Postes --------------------------------------------------------------------------------------------------

  @Get('assets')
  @Header('Cache-Control', 'no-store')
  async listAssets(@Headers() headers: Headed, @Query() query: Record<string, unknown>) {
    return this.assets.list(await this.scope(headers), AssetsService.parse(query));
  }

  @Post('assets')
  @HttpCode(201)
  async createAsset(
    @Headers() headers: Headed,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<{
      name: string;
      groupId: string;
      serial?: string;
      responsible?: string;
      tags?: string[];
      lifecycle?: 'inService' | 'inStock';
    }>('AssetInput', body);
    return tagged(
      response,
      await this.assets.create(await this.scope(headers), lowerIds(input), trace(request)),
    );
  }

  @Get('assets/:assetId')
  @Header('Cache-Control', 'no-store')
  async readAsset(
    @Param('assetId') id: string,
    @Headers() headers: Headed,
    @Res({ passthrough: true }) response: Response,
  ) {
    return tagged(response, await this.assets.read(await this.scope(headers), requireUuid(id)));
  }

  @Put('assets/:assetId')
  async updateAsset(
    @Param('assetId') id: string,
    @Headers() headers: Headed,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<{ name: string; serial?: string; tags: string[] }>(
      'AssetUpdate',
      body,
    );
    return tagged(
      response,
      await this.assets.update(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        input,
        trace(request),
      ),
    );
  }

  @Post('assets/:assetId/lifecycle')
  @HttpCode(200)
  async changeLifecycle(
    @Param('assetId') id: string,
    @Headers() headers: Headed,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<{ lifecycle: Lifecycle; reason: string; maintenanceUntil?: string }>(
      'LifecycleChange',
      body,
    );
    return tagged(
      response,
      await this.assets.changeLifecycle(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        input,
        trace(request),
      ),
    );
  }

  @Get('assets/:assetId/assignments')
  @Header('Cache-Control', 'no-store')
  async listAssignments(@Param('assetId') id: string, @Headers() headers: Headed) {
    return this.assets.assignments(await this.scope(headers), requireUuid(id));
  }

  @Post('assets/:assetId/assignments')
  @HttpCode(200)
  async assign(
    @Param('assetId') id: string,
    @Headers() headers: Headed,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const input = this.checked<{ groupId: string; reason: string; responsible?: string }>(
      'AssignmentInput',
      body,
    );
    return tagged(
      response,
      await this.assets.assign(
        await this.scope(headers),
        requireUuid(id),
        expectedRevision(ifMatchOf(headers)),
        lowerIds(input),
        trace(request),
      ),
    );
  }

  @Get('assets/:assetId/events')
  @Header('Cache-Control', 'no-store')
  async listEvents(@Param('assetId') id: string, @Headers() headers: Headed) {
    return this.assets.events(await this.scope(headers), requireUuid(id));
  }

  @Get('assets/:assetId/labels')
  @Header('Cache-Control', 'no-store')
  async readLabel(@Param('assetId') id: string, @Headers() headers: Headed) {
    return this.labels.current(await this.scope(headers), requireUuid(id));
  }

  @Post('assets/:assetId/labels')
  @HttpCode(201)
  async issueLabel(
    @Param('assetId') id: string,
    @Headers() headers: Headed,
    @Req() request: EdgeRequest,
  ) {
    return this.labels.issue(await this.scope(headers), requireUuid(id), trace(request));
  }

  /** Résolution d'un QR ; sans en-tête d'organisation, la recherche couvre tout le serveur. */
  @Post('labels/lookup')
  @HttpCode(200)
  @Header('Cache-Control', 'no-store')
  async lookupLabel(@Headers() headers: Headed, @Body() body: unknown) {
    const input = this.checked<{ reference: string }>('QrLookup', body);
    const scope =
      headers['x-organization-id'] === undefined ? undefined : await this.scope(headers);
    return this.labels.lookup(scope, input.reference);
  }

  @Get('tags')
  @Header('Cache-Control', 'no-store')
  async listTags(@Headers() headers: Headed) {
    return this.assets.tags(await this.scope(headers));
  }

  @Get('refusals')
  @Header('Cache-Control', 'no-store')
  listRefusals(@Query() query: Record<string, unknown>) {
    return this.refusals.list(query);
  }

  private scope(headers: Headed) {
    return resolveOrganization(this.runtime, headers['x-organization-id']);
  }

  private checked<T>(schema: ContractSchemaName, body: unknown): T {
    const outcome = this.runtime.validator.validate(schema, body);
    if (!outcome.valid) {
      throw Problems.invalidRequest(outcome.reason);
    }
    return body as T;
  }
}

function trace(request: EdgeRequest): string {
  return request.traceId ?? randomUUID();
}

function ifMatchOf(headers: Headed): string | undefined {
  const value = headers['if-match'];
  return Array.isArray(value) ? value[0] : value;
}

/** Ajoute l'ETag (révision forte) d'une ressource versionnée. */
function tagged<T extends { revision: number }>(response: Response, body: T): T {
  response.setHeader('ETag', `"${body.revision}"`);
  return body;
}

/** Identifiants d'un corps ramenés en minuscules (les UUID du contrat sont insensibles à la casse). */
function lowerIds<T extends { groupId?: string; siteId?: string }>(input: T): T {
  return {
    ...input,
    ...(input.groupId === undefined ? {} : { groupId: input.groupId.toLowerCase() }),
    ...(input.siteId === undefined ? {} : { siteId: input.siteId.toLowerCase() }),
  };
}
