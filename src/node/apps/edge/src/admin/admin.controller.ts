import { randomUUID } from 'node:crypto';
import {
  Body,
  Controller,
  Get,
  Header,
  HttpCode,
  Param,
  Post,
  Query,
  Req,
  UseGuards,
} from '@nestjs/common';
import { Problems } from '../common/problem';
import { SeriesService } from '../history/series.service';
import { AdminGuard } from '../http/guards';
import type { EdgeRequest } from '../runtime';
import { AdminService, requireUuid } from './admin.service';

/** API d'administration locale (127.0.0.1, jeton) du gestionnaire graphique du serveur. */
@Controller('admin/v1')
@UseGuards(AdminGuard)
export class AdminController {
  constructor(
    private readonly admin: AdminService,
    private readonly series: SeriesService,
  ) {}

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
