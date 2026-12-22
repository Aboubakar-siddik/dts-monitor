import { Body, Controller, Header, HttpCode, Post, Req, UseGuards } from '@nestjs/common';
import { Inject } from '@nestjs/common';
import { randomUUID } from 'node:crypto';
import { Problems } from '../common/problem';
import type { ContractSchemaName } from '../contract/contract-validator';
import { AgentEndpointGuard } from '../http/guards';
import { EDGE_RUNTIME, type EdgeRequest, type EdgeRuntime } from '../runtime';
import { type CallerInfo, EnrollmentService } from './enrollment.service';

/** Opérations d'enrôlement (sans certificat client) : enrollAgent, issueEnrollmentChallenge, resumeAgent. */
@Controller('edge/v1/enrollments')
@UseGuards(AgentEndpointGuard)
export class EnrollmentController {
  constructor(
    private readonly enrollment: EnrollmentService,
    @Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime,
  ) {}

  @Post()
  @HttpCode(201)
  @Header('Cache-Control', 'no-store')
  enroll(@Body() body: unknown, @Req() request: EdgeRequest) {
    return this.enrollment.enroll(this.checked('EnrollmentRequest', body), callerOf(request));
  }

  @Post('challenges')
  @HttpCode(201)
  @Header('Cache-Control', 'no-store')
  challenge(@Body() body: unknown, @Req() request: EdgeRequest) {
    const checked = this.checked<{ requestId: string }>('ChallengeRequest', body);
    return this.enrollment.issueChallenge(checked.requestId, callerOf(request));
  }

  @Post('resume')
  @HttpCode(200)
  @Header('Cache-Control', 'no-store')
  resume(@Body() body: unknown, @Req() request: EdgeRequest) {
    return this.enrollment.resume(this.checked('ResumeRequest', body), callerOf(request));
  }

  private checked<T>(schema: ContractSchemaName, body: unknown): T {
    const outcome = this.runtime.validator.validate(schema, body);
    if (!outcome.valid) {
      throw Problems.invalidRequest(outcome.reason);
    }
    return body as T;
  }
}

/** Adresse, agent utilisateur et trace d'une requête. */
export function callerOf(request: EdgeRequest): CallerInfo {
  return {
    address: request.socket.remoteAddress ?? 'inconnue',
    userAgent: request.headers['user-agent'],
    traceId: request.traceId ?? randomUUID(),
  };
}
