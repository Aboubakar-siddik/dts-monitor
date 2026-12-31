import { readFileSync } from 'node:fs';
import Ajv2020, { type ErrorObject, type ValidateFunction } from 'ajv/dist/2020';
import addFormats from 'ajv-formats';
import { locateResource } from '../common/resources';

const CONTRACT_ID = 'https://dts-monitor.local/contract';

/** Schémas du contrat utilisés par le serveur local minimal. */
export type ContractSchemaName =
  | 'EnrollmentRequest'
  | 'Enrollment'
  | 'ChallengeRequest'
  | 'Challenge'
  | 'ResumeRequest'
  | 'Heartbeat'
  | 'Contact'
  | 'CollectionPolicy'
  | 'ApplicationResult'
  | 'Receipt'
  | 'RenewalRequest'
  | 'RenewedCertificate'
  | 'LocalBatch'
  | 'BatchResult'
  | 'SeriesPointPage'
  | 'Rule'
  | 'RuleList'
  | 'RuleUpdate'
  | 'Incident'
  | 'IncidentPage'
  | 'IncidentDetail'
  | 'Transition'
  | 'OrganizationInput'
  | 'SiteInput'
  | 'GroupInput'
  | 'AssetInput'
  | 'AssetUpdate'
  | 'LifecycleChange'
  | 'AssignmentInput'
  | 'QrLookup'
  | 'Organization'
  | 'OrganizationPage'
  | 'Location'
  | 'LocationPage'
  | 'Asset'
  | 'AssetPage'
  | 'AssignmentPage'
  | 'AssetEventPage'
  | 'QrReference'
  | 'LabelResolution'
  | 'TagList'
  | 'RefusalPage'
  | 'Problem';

const SCHEMA_NAMES: readonly ContractSchemaName[] = [
  'EnrollmentRequest',
  'Enrollment',
  'ChallengeRequest',
  'Challenge',
  'ResumeRequest',
  'Heartbeat',
  'Contact',
  'CollectionPolicy',
  'ApplicationResult',
  'Receipt',
  'RenewalRequest',
  'RenewedCertificate',
  'LocalBatch',
  'BatchResult',
  'SeriesPointPage',
  'Rule',
  'RuleList',
  'RuleUpdate',
  'Incident',
  'IncidentPage',
  'IncidentDetail',
  'Transition',
  'OrganizationInput',
  'SiteInput',
  'GroupInput',
  'AssetInput',
  'AssetUpdate',
  'LifecycleChange',
  'AssignmentInput',
  'QrLookup',
  'Organization',
  'OrganizationPage',
  'Location',
  'LocationPage',
  'Asset',
  'AssetPage',
  'AssignmentPage',
  'AssetEventPage',
  'QrReference',
  'LabelResolution',
  'TagList',
  'RefusalPage',
  'Problem',
];

/** Résultat d'une validation. */
export type ValidationOutcome = { valid: true } | { valid: false; reason: string };

/**
 * Valide les corps échangés avec le contrat OpenAPI de référence (`contracts/openapi/dts-monitor.openapi.json`),
 * sans recopie des schémas : toute évolution du contrat s'applique ici. Mode strict d'Ajv : un mot-clé inconnu
 * dans le contrat arrête le démarrage plutôt que d'être ignoré.
 */
export class ContractValidator {
  private readonly validators = new Map<ContractSchemaName, ValidateFunction>();
  readonly contractVersion: string;

  constructor(
    contractPath = locateResource(
      'dts-monitor.openapi.json',
      'contracts/openapi/dts-monitor.openapi.json',
    ),
  ) {
    const document = JSON.parse(readFileSync(contractPath, 'utf8')) as {
      info: { version: string };
      components: { schemas: Record<string, unknown> };
    };
    this.contractVersion = document.info.version;
    // Les références internes du contrat (#/components/schemas/…) sont réécrites vers $defs.
    const definitions = JSON.parse(
      JSON.stringify(document.components.schemas).replaceAll('#/components/schemas/', '#/$defs/'),
    ) as Record<string, unknown>;
    // strictRequired désactivé : le contrat exige légitimement des propriétés dans des branches if/then (DeliveryResult).
    const ajv = new Ajv2020({
      strict: true,
      strictTypes: false,
      strictRequired: false,
      allErrors: false,
    });
    addFormats(ajv);
    ajv.addSchema({ $id: CONTRACT_ID, $defs: definitions });
    for (const name of SCHEMA_NAMES) {
      const validate = ajv.getSchema(`${CONTRACT_ID}#/$defs/${name}`);
      if (validate === undefined) {
        throw new Error(`Schéma ${name} absent du contrat ${this.contractVersion}.`);
      }
      this.validators.set(name, validate);
    }
  }

  /** Valide une valeur. */
  validate(name: ContractSchemaName, value: unknown): ValidationOutcome {
    const validate = this.validators.get(name);
    if (validate === undefined) {
      throw new Error(`Schéma ${name} non chargé.`);
    }
    if (validate(value)) {
      return { valid: true };
    }
    return { valid: false, reason: describe(validate.errors ?? []) };
  }
}

function describe(errors: readonly ErrorObject[]): string {
  const first = errors[0];
  if (first === undefined) {
    return 'Contenu non conforme.';
  }
  const where = first.instancePath.length > 0 ? first.instancePath : '(racine)';
  return `${where} ${first.message ?? 'non conforme'}`.slice(0, 240);
}
