import { hostname, networkInterfaces } from 'node:os';

/** Noms et adresses couverts par le certificat du serveur. */
export interface ServerNames {
  readonly dns: readonly string[];
  readonly ip: readonly string[];
}

/**
 * Nom de la machine, `localhost`, 127.0.0.1 et toutes les adresses IPv4 non internes des interfaces actives :
 * l'agent peut joindre le serveur par l'une quelconque de ses adresses du réseau local sans exception de certificat.
 * Les adresses IPv4 de liaison locale (169.254.0.0/16) sont exclues : elles ne sont pas stables.
 */
export function currentServerNames(): ServerNames {
  const dns = new Set<string>(['localhost']);
  const machine = hostname().trim().toLowerCase();
  if (/^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)*$/.test(machine)) {
    dns.add(machine);
  }
  const ip = new Set<string>(['127.0.0.1']);
  for (const addresses of Object.values(networkInterfaces())) {
    for (const address of addresses ?? []) {
      if (
        address.family === 'IPv4' &&
        !address.internal &&
        !address.address.startsWith('169.254.')
      ) {
        ip.add(address.address);
      }
    }
  }
  return { dns: [...dns].sort(), ip: [...ip].sort(compareIpv4) };
}

/** Adresses IPv4 du réseau local (hors boucle locale), pour l'affichage dans le gestionnaire. */
export function lanAddresses(names: ServerNames): string[] {
  return names.ip.filter((address) => address !== '127.0.0.1');
}

function compareIpv4(left: string, right: string): number {
  const a = left.split('.').map(Number);
  const b = right.split('.').map(Number);
  for (let index = 0; index < 4; index += 1) {
    const difference = (a[index] ?? 0) - (b[index] ?? 0);
    if (difference !== 0) {
      return difference;
    }
  }
  return 0;
}
