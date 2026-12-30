import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import Ajv2020 from 'ajv/dist/2020';
import addFormats from 'ajv-formats';
import { beforeAll, describe, expect, it } from 'vitest';

type JsonValue = null | boolean | number | string | JsonValue[] | { [key: string]: JsonValue };
type JsonObject = { [key: string]: JsonValue };

const contract = JSON.parse(
  readFileSync(resolve(__dirname, '../../contracts/openapi/dts-monitor.openapi.json'), 'utf-8'),
) as JsonObject & { components: { schemas: Record<string, JsonValue> }; paths: JsonObject };

const SCHEMA_ID = 'urn:dts-monitor:openapi';

/** Réécrit les références OpenAPI vers les définitions JSON Schema du document chargé. */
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

/** Recherche les exemples placés à côté d'un schéma dans les opérations du contrat. */
function collectExamples(
  value: JsonValue,
  path: string[] = [],
): Array<[string, JsonValue, JsonValue]> {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return [];
  const found: Array<[string, JsonValue, JsonValue]> = [];
  if ('schema' in value && 'example' in value) {
    found.push([path.join(' > '), value.schema ?? null, value.example ?? null]);
  }
  for (const [key, child] of Object.entries(value)) {
    found.push(...collectExamples(child, [...path, key]));
  }
  return found;
}

// Mode strict conservé, sauf « strictRequired » : les clauses required placées dans if/then
// référencent des propriétés déclarées au niveau parent, ce qui est valide en JSON Schema 2020-12.
const ajv = new Ajv2020({ strict: true, strictRequired: false, allErrors: true });
addFormats(ajv);
ajv.addVocabulary(['example']);

function validatorFor(schemaName: string) {
  return (
    ajv.getSchema(`${SCHEMA_ID}#/$defs/${schemaName}`) ??
    ajv.compile({ $ref: `${SCHEMA_ID}#/$defs/${schemaName}` })
  );
}

describe('contrat OpenAPI de référence', () => {
  beforeAll(() => {
    ajv.addSchema({ $id: SCHEMA_ID, $defs: rewriteReferences(contract.components.schemas) });
  });

  it('compile chaque schéma de composant', () => {
    for (const name of Object.keys(contract.components.schemas)) {
      expect(() => validatorFor(name), name).not.toThrow();
    }
  });

  it('valide chaque exemple intégré aux opérations', () => {
    const examples = collectExamples(contract.paths);
    expect(examples.length).toBeGreaterThan(0);
    for (const [location, schema, example] of examples) {
      const validate = ajv.compile(rewriteReferences(schema) as object);
      expect(validate(example), `${location} : ${ajv.errorsText(validate.errors)}`).toBe(true);
    }
  });

  const measuredAt = '2026-12-17T08:00:00Z';
  const reading = {
    metric: 'cpu.usage',
    component: 'system',
    measuredAt,
    unit: 'percent',
    quality: 'valid',
    value: 0,
  };
  const unavailable = {
    metric: 'temperature',
    component: 'cpu0',
    measuredAt,
    unit: 'celsius',
    quality: 'unsupported',
  };
  const aggregate = {
    kind: 'aggregate',
    assetAlias: '03df4dc2-f48a-4b18-b9d9-8582df60ffee',
    start: measuredAt,
    seconds: 300,
    values: [
      { metric: 'cpu.usage', unit: 'percent', validCount: 5, expectedCount: 5, average: 33.4 },
    ],
  };

  const resumeId = '0b3c2a7e-5d1f-4e8a-9c6b-1f2e3d4c5b6a';
  const validChallenge = 'q3Vb8H2nC0d9JkLm4PzR7sT1uWxY5aE6fGhIjKoQ0r8';
  const diskItem = { kind: 'disk', label: 'Disque système' };
  const tooManyAttributes = Object.fromEntries(
    Array.from({ length: 21 }, (_unused, index) => [`disk.extra${index}`, 'x']),
  );

  const cases: Array<[label: string, schemaName: string, value: unknown, expected: boolean]> = [
    ['un zéro réellement mesuré', 'Reading', reading, true],
    ['une température indisponible', 'Unavailable', unavailable, true],
    [
      'une valeur fictive sur une donnée indisponible',
      'Unavailable',
      { ...unavailable, value: 0 },
      false,
    ],
    ['un pourcentage supérieur à 100', 'Reading', { ...reading, value: 105 }, false],
    ['une unité incompatible avec la mesure', 'Reading', { ...reading, unit: 'bytes' }, false],
    [
      'une date sans fuseau UTC',
      'Reading',
      { ...reading, measuredAt: '2026-12-17T08:00:00' },
      false,
    ],
    ['un agrégat autorisé', 'SharedAggregate', aggregate, true],
    [
      'un identifiant réseau ajouté à un agrégat partagé',
      'SharedAggregate',
      { ...aggregate, mac: 'x' },
      false,
    ],
    [
      'des attributs d’inventaire valides',
      'InventoryItem',
      { ...diskItem, attributes: { 'disk.mediaType': 'SSD', 'disk.busType': 'NVMe' } },
      true,
    ],
    [
      'une clé d’attribut mal formée',
      'InventoryItem',
      { ...diskItem, attributes: { MediaType: 'SSD' } },
      false,
    ],
    [
      'plus de 20 attributs',
      'InventoryItem',
      { ...diskItem, attributes: tooManyAttributes },
      false,
    ],
    [
      'une valeur d’attribut vide',
      'InventoryItem',
      { ...diskItem, attributes: { 'disk.mediaType': '' } },
      false,
    ],
    [
      'une reprise avec défi et preuve',
      'ResumeRequest',
      { requestId: resumeId, challenge: validChallenge, proof: 'MEUCIQ-abc_123' },
      true,
    ],
    [
      'une reprise sans défi',
      'ResumeRequest',
      { requestId: resumeId, proof: 'MEUCIQ-abc_123' },
      false,
    ],
    [
      'un défi de longueur incorrecte',
      'Challenge',
      { requestId: resumeId, challenge: 'trop-court', expiresAt: measuredAt },
      false,
    ],
    [
      'une preuve hors base64url',
      'ResumeRequest',
      { requestId: resumeId, challenge: validChallenge, proof: 'abc+/=' },
      false,
    ],
    [
      'un rejet de lot sans code',
      'DeliveryResult',
      { id: '8f7d67c2-c6b4-453d-a12a-f643e43c4601', status: 'rejected' },
      false,
    ],
  ];

  it.each(cases)('%s (%s) : accepté attendu = %s', (_label, schemaName, value, expected) => {
    expect(validatorFor(schemaName)(value)).toBe(expected);
  });
});
