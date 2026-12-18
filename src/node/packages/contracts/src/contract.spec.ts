import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, expectTypeOf, it } from 'vitest';
import { CONTRACT_VERSION, type components } from './index';

const contractPath = resolve(__dirname, '../../../../../contracts/openapi/pc-sentinel.openapi.json');

describe('types générés du contrat', () => {
  it('correspondent à la version du contrat de référence', () => {
    const contract = JSON.parse(readFileSync(contractPath, 'utf-8')) as { info: { version: string } };
    expect(CONTRACT_VERSION).toBe(contract.info.version);
  });

  it('exposent les statuts de livraison attendus par l\'agent', () => {
    type DeliveryStatus = components['schemas']['DeliveryResult']['status'];
    expectTypeOf<DeliveryStatus>().toEqualTypeOf<
      'accepted' | 'duplicate' | 'retry' | 'rejected' | 'conflict'
    >();
  });
});
