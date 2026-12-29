import { randomUUID } from 'node:crypto';
import {
  Body,
  Controller,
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
import { IncidentsService } from '../alerts/incidents';
import { type RuleUpdate, RulesService } from '../alerts/rules';
import { Problems } from '../common/problem';
import type { ContractSchemaName } from '../contract/contract-validator';
import { SeriesService } from '../history/series.service';
import { AdminGuard } from '../http/guards';
import { EDGE_RUNTIME, type EdgeRequest, type EdgeRuntime } from '../runtime';
import { AdminService, requireUuid } from './admin.service';

/** API d'administration locale (127.0.0.1, jeton) du gestionnaire graphique du serveur. */
@Controller('admin/v1')
@UseGuards(AdminGuard)
export class AdminController {
  constructor(
    private readonly admin: AdminService,
    private readonly series: SeriesService,
    private readonly rules: RulesService,
    private readonly incidents: IncidentsService,
    @Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime,
  ) {}

  /** Règles d'alerte actives (RuleList du contrat). */
  @Get('rules')
  @Header('Cache-Control', 'no-store')
  listRules() {
    return this.rules.list();
  }

  /** Modification d'une règle (RuleUpdate) : nouvelle version si la version attendue est la version active. */
  @Put('rules/:code')
  updateRule(@Param('code') code: string, @Body() body: unknown, @Req() request: EdgeRequest) {
    if (!/^[a-z][a-z0-9.]{2,63}$/.test(code)) {
      throw Problems.invalidRequest('Code de règle invalide.');
    }
    return this.rules.update(
      code,
      this.checked<RuleUpdate>('RuleUpdate', body),
      request.traceId ?? randomUUID(),
    );
  }

  /** Incidents (IncidentPage) : filtres state, active, assetId ; pagination par curseur. */
  @Get('incidents')
  @Header('Cache-Control', 'no-store')
  listIncidents(@Query() query: Record<string, unknown>) {
    return this.incidents.list(IncidentsService.parse(query));
  }

  /** Incident et transitions (IncidentDetail) ; l'ETag porte la révision. */
  @Get('incidents/:incidentId')
  @Header('Cache-Control', 'no-store')
  async incident(
    @Param('incidentId') incidentId: string,
    @Res({ passthrough: true }) response: Response,
  ) {
    const detail = await this.incidents.detail(requireUuid(incidentId));
    response.setHeader('ETag', `"${detail.incident.revision}"`);
    return detail;
  }

  /** Décision sur un incident (Transition) avec If-Match. */
  @Post('incidents/:incidentId/transitions')
  @HttpCode(200)
  async changeIncident(
    @Param('incidentId') incidentId: string,
    @Headers('if-match') ifMatch: string | undefined,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
    @Res({ passthrough: true }) response: Response,
  ) {
    const incident = await this.incidents.transition(
      requireUuid(incidentId),
      ifMatch,
      this.checked<{ action: 'acknowledge' | 'assign' | 'close' | 'reopen'; comment?: string }>(
        'Transition',
        body,
      ),
      request.traceId ?? randomUUID(),
    );
    response.setHeader('ETag', `"${incident.revision}"`);
    return incident;
  }

  /** Séries d'un bien au format readSeries du contrat (provisoire, H3) : brut, horaire ou journalier selon la durée. */
  @Get('assets/:assetId/series')
  @Header('Cache-Control', 'no-store')
  assetSeries(@Param('assetId') assetId: string, @Query() query: Record<string, unknown>) {
    return this.series.read(SeriesService.parse(requireUuid(assetId), query));
  }

  @Get('status')
  @Header('Cache-Control', 'no-store')
  status() {
    return this.admin.status();
  }

  @Post('invitations')
  @HttpCode(201)
  @Header('Cache-Control', 'no-store')
  createInvitation(@Body() body: unknown, @Req() request: EdgeRequest) {
    const groupId = readOptionalUuid(body, 'groupId');
    return this.admin.createInvitation(groupId, request.traceId ?? randomUUID());
  }

  @Get('installations')
  @Header('Cache-Control', 'no-store')
  installations() {
    return this.admin.listInstallations();
  }

  @Get('installations/:installationId')
  @Header('Cache-Control', 'no-store')
  installation(@Param('installationId') installationId: string) {
    return this.admin.installationDetail(requireUuid(installationId));
  }

  @Post('installations/:installationId/revocations')
  @HttpCode(200)
  revoke(
    @Param('installationId') installationId: string,
    @Body() body: unknown,
    @Req() request: EdgeRequest,
  ) {
    const reason = (body as { reason?: unknown } | null)?.reason;
    if (typeof reason !== 'string' || reason.trim().length === 0 || reason.length > 180) {
      throw Problems.invalidRequest('/reason doit contenir de 1 à 180 caractères.');
    }
    return this.admin.revoke(
      requireUuid(installationId),
      reason.trim(),
      request.traceId ?? randomUUID(),
    );
  }

  private checked<T>(schema: ContractSchemaName, body: unknown): T {
    const outcome = this.runtime.validator.validate(schema, body);
    if (!outcome.valid) {
      throw Problems.invalidRequest(outcome.reason);
    }
    return body as T;
  }
}

function readOptionalUuid(body: unknown, name: string): string | undefined {
  if (body === undefined || body === null) {
    return undefined;
  }
  if (typeof body !== 'object' || Array.isArray(body)) {
    throw Problems.invalidRequest('Objet JSON attendu.');
  }
  const value = (body as Record<string, unknown>)[name];
  if (value === undefined) {
    return undefined;
  }
  if (
    typeof value !== 'string' ||
    !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(value)
  ) {
    throw Problems.invalidRequest(`/${name} doit être un UUID.`);
  }
  return value.toLowerCase();
}
