import { readFileSync } from 'node:fs';
import Ajv2020, { type ErrorObject, type ValidateFunction } from 'ajv/dist/2020';
import addFormats from 'ajv-formats';
import { locateResource } from '../common/resources';

const CONTRACT_ID = 'https://pc-sentinel.local/contract';

/** Sch�mas du contrat utilis�s par le serveur local minimal. */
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
  'Problem',
];

/** R�sultat d'une validation. */
export type ValidationOutcome = { valid: true } | { valid: false; reason: string };

/**
 * Valide les corps �chang�s avec le contrat OpenAPI de r�f�rence (`contracts/openapi/pc-sentinel.openapi.json`),
 * sans recopie des sch�mas : toute �volution du contrat s'applique ici. Mode strict d'Ajv : un mot-cl� inconnu
 * dans le contrat arr�te le d�marrage plut�t que d'�tre ignor�.
 */
export class ContractValidator {
  private readonly validators = new Map<ContractSchemaName, ValidateFunction>();
  readonly contractVersion: string;

  constructor(
    contractPath = locateResource(
      'pc-sentinel.openapi.json',
      'contracts/openapi/pc-sentinel.openapi.json',
    ),
  ) {
    const document = JSON.parse(readFileSync(contractPath, 'utf8')) as {
      info: { version: string };
      components: { schemas: Record<string, unknown> };
    };
    this.contractVersion = document.info.version;
    // Les r�f�rences internes du contrat (#/components/schemas/�) sont r��crites vers $defs.
    const definitions = JSON.parse(
      JSON.stringify(document.components.schemas).replaceAll('#/components/schemas/', '#/$defs/'),
    ) as Record<string, unknown>;
    // strictRequired d�sactiv� : le contrat exige l�gitimement des propri�t�s dans des branches if/then (DeliveryResult).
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
        throw new Error(`Sch�ma ${name} absent du contrat ${this.contractVersion}.`);
      }
      this.validators.set(name, validate);
    }
  }

  /** Valide une valeur. */
  validate(name: ContractSchemaName, value: unknown): ValidationOutcome {
    const validate = this.validators.get(name);
    if (validate === undefined) {
      throw new Error(`Sch�ma ${name} non charg�.`);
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
