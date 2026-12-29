import { type DynamicModule, Module } from '@nestjs/common';
import { APP_FILTER } from '@nestjs/core';
import { AdminController } from './admin/admin.controller';
import { AdminService } from './admin/admin.service';
import { AgentController } from './agent/agent.controller';
import { AgentService } from './agent/agent.service';
import { BatchIngestionService } from './agent/batch-ingestion.service';
import { IncidentsService } from './alerts/incidents';
import { RulesService } from './alerts/rules';
import { EnrollmentController } from './enrollment/enrollment.controller';
import { EnrollmentService } from './enrollment/enrollment.service';
import { SeriesService } from './history/series.service';
import { AdminGuard, AgentEndpointGuard, AgentIdentityGuard } from './http/guards';
import { ProblemFilter } from './http/problem.filter';
import { EDGE_RUNTIME, type EdgeRuntime } from './runtime';

/**
 * Module racine du serveur local (tranche minimale, conception 5.0) : enrôlement, opérations de l'agent,
 * administration locale. Les dépendances partagées (base, autorité, contexte) sont construites avant NestJS.
 */
@Module({})
export class EdgeModule {
  static forRoot(runtime: EdgeRuntime): DynamicModule {
    return {
      module: EdgeModule,
      controllers: [EnrollmentController, AgentController, AdminController],
      providers: [
        { provide: EDGE_RUNTIME, useValue: runtime },
        { provide: APP_FILTER, useClass: ProblemFilter },
        EnrollmentService,
        AgentService,
        BatchIngestionService,
        AdminService,
        SeriesService,
        RulesService,
        IncidentsService,
        AgentEndpointGuard,
        AgentIdentityGuard,
        AdminGuard,
      ],
    };
  }
}
