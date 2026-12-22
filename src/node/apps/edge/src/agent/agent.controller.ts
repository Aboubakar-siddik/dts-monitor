import { randomUUID } from 'node:crypto';
import {
  Body,
  Controller,
  Get,
  Header,
  HttpCode,
  Inject,
  Post,
  Req,
  UseGuards,
} from '@nestjs/common';
import { Problems } from '../common/problem';
import type { ContractSchemaName } from '../contract/contract-validator';
import { AgentIdentityGuard } from '../http/guards';
import { type AgentIdentity, EDGE_RUNTIME, type EdgeRequest, type EdgeRuntime } from '../runtime';
import { AgentService } from './agent.service';
import { BatchIngestionService } from './batch-ingestion.service';

/** Opérations de l'agent authentifié par certificat client (mTLS). */
@Controller('edge/v1/agent')
@UseGuards(AgentIdentityGuard)
export class AgentController {
  constructor(
    private readonly agents: AgentService,
    private readonly batches: BatchIngestionService,
    @Inject(EDGE_RUNTIME) private readonly runtime: EdgeRuntime,
  ) {}

  @Post('contact')
  @HttpCode(200)
  contact(@Body() body: unknown, @Req() request: EdgeRequest) {
    return this.agents.recordContact(identity(request), this.checked('Heartbeat', body));
  }

  @Get('policy')
  policy(@Req() request: EdgeRequest) {
    return this.agents.readPolicy(identity(request));
  }

  @Post('policy-results')
  @HttpCode(200)
  policyResult(@Body() body: unknown, @Req() request: EdgeRequest) {
    return this.agents.recordPolicyResult(
      identity(request),
      this.checked('ApplicationResult', body),
      request.traceId ?? randomUUID(),
    );
  }

  @Post('certificate')
  @HttpCode(200)
  @Header('Cache-Control', 'no-store')
  renew(@Body() body: unknown, @Req() request: EdgeRequest) {
    const checked = this.checked<{ certificateRequest: string }>('RenewalRequest', body);
    return this.agents.renewCertificate(
      identity(request),
      checked.certificateRequest,
      request.traceId ?? randomUUID(),
      request.headers['user-agent'],
    );
  }

  @Post('batches')
  @HttpCode(200)
  receive(@Body() body: unknown, @Req() request: EdgeRequest) {
    return this.batches.receive(identity(request), BatchIngestionService.checkEnvelope(body));
  }

  private checked<T>(schema: ContractSchemaName, body: unknown): T {
    const outcome = this.runtime.validator.validate(schema, body);
    if (!outcome.valid) {
      throw Problems.invalidRequest(outcome.reason);
    }
    return body as T;
  }
}

function identity(request: EdgeRequest): AgentIdentity {
  if (request.agent === undefined) {
    throw Problems.identityRequired();
  }
  return request.agent;
}
