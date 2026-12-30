import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import Ajv2020 from 'ajv/dist/2020';
import addFormats from 'ajv-formats';
import { describe, expect, it } from 'vitest';

type JsonValue = null | boolean | number | string | JsonValue[] | { [key: string]: JsonValue };

const root = resolve(__dirname, '../..');
const contract = JSON.parse(
  readFileSync(resolve(root, 'contracts/openapi/dts-monitor.openapi.json'), 'utf-8'),
) as { components: { schemas: Record<string, JsonValue> } };
const examplesDirectory = resolve(root, 'contracts/examples/agent');
const manifest = JSON.parse(
  readFileSync(resolve(examplesDirectory, 'manifest.json'), 'utf-8'),
) as Record<string, string>;

const SCHEMA_ID = 'urn:dts-monitor:openapi';

function rewriteReferences(value: JsonValue): JsonValue {
  if (Array.isArray(value)) return value.map(rewriteReferences);
  if (value && typeof value === 'object') {
    return Object.fromEntries(
      Object.entries(value).map(([key, child]) =>
        key === '$ref' && typeof child === 'string'
          ? [key, child.replace('#/components/schemas/', `${SCHEMA_ID}#/$defs/`)]
          : [key, rewriteReferences(child)],
      ),
    );
  }
  return value;
}

const ajv = new Ajv2020({ strict: true, strictRequired: false, allErrors: true });
addFormats(ajv);
ajv.addVocabulary(['example']);
ajv.addSchema({ $id: SCHEMA_ID, $defs: rewriteReferences(contract.components.schemas) });

/** Schémas des huit opérations de l'agent (requêtes et réponses) et de l'erreur normalisée (contrat 0.5.0). */
const agentSchemas = [
  'EnrollmentRequest',
  'ChallengeRequest',
  'Challenge',
  'ResumeRequest',
  'Enrollment',
  'CollectionPolicy',
  'Heartbeat',
  'Contact',
  'ApplicationResult',
  'Receipt',
  'BatchRequest',
  'BatchResult',
  'RenewalRequest',
  'RenewedCertificate',
  'Problem',
];

describe("exemples produits par l'agent C#", () => {
  it("couvrent chaque schéma échangé par l'agent", () => {
    expect(new Set(Object.values(manifest))).toEqual(new Set(agentSchemas));
  });

  it.each(Object.entries(manifest))('%s est conforme au schéma %s', (file, schema) => {
    const example = JSON.parse(readFileSync(resolve(examplesDirectory, file), 'utf-8')) as unknown;
    const validate = ajv.getSchema(`${SCHEMA_ID}#/$defs/${schema}`);
    expect(validate, schema).toBeDefined();
    expect(validate?.(example), ajv.errorsText(validate?.errors)).toBe(true);
  });
});
