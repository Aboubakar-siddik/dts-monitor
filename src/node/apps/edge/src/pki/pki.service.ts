import 'reflect-metadata';
import {
  createHash,
  createPublicKey,
  randomBytes,
  verify as verifySignature,
  webcrypto,
} from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import * as x509 from '@peculiar/x509';
import { Problems } from '../common/problem';
import { currentServerNames, type ServerNames } from './network-names';

x509.cryptoProvider.set(webcrypto as unknown as Crypto);

const EC_ALGORITHM = { name: 'ECDSA', namedCurve: 'P-256', hash: 'SHA-256' } as const;
const SIGNING_ALGORITHM = { name: 'ECDSA', hash: 'SHA-256' } as const;
const DAY_MS = 86_400_000;

/** Durées de validité (conception 5.0, E5-2 et E5-3). */
export const Validity = {
  authorityYears: 10,
  serverDays: 365,
  agentDays: 120,
  /** Le certificat serveur est réémis quand il lui reste moins de 30 jours. */
  serverRenewalDays: 30,
  /** Tolérance d'horloge appliquée au début de validité des certificats d'agents (vérifiés par l'horloge du serveur). */
  backdateMs: 5 * 60_000,
  /** Antidatage du certificat serveur : un agent dont l'horloge retarde (jusqu'à un jour) l'accepte quand même. */
  serverBackdateMs: DAY_MS,
} as const;

const OID_SERVER_AUTH = '1.3.6.1.5.5.7.3.1';
const OID_CLIENT_AUTH = '1.3.6.1.5.5.7.3.2';

/** Certificat émis pour une installation. */
export interface IssuedCertificate {
  /** Certificat seul (PEM). */
  readonly pem: string;
  /** Certificat suivi de la chaîne de l'autorité (réponse au contrat). */
  readonly chainPem: string;
  /** SHA-256 du certificat DER. */
  readonly fingerprint: Buffer;
  readonly notBefore: Date;
  readonly notAfter: Date;
}

/** Demande PKCS#10 vérifiée. */
export interface VerifiedCertificateRequest {
  /** Clé publique au format SubjectPublicKeyInfo DER. */
  readonly spki: Buffer;
  /** SHA-256 de la clé publique. */
  readonly keyDigest: Buffer;
}

/** Éléments TLS du point d'accès des agents. */
export interface TlsMaterial {
  readonly key: string;
  /** Certificat serveur suivi de l'autorité : chaîne complète présentée aux agents. */
  readonly cert: string;
  /** Autorité acceptée pour les certificats clients. */
  readonly ca: string;
}

/** Fichiers de l'autorité et du serveur, dans `<dossier de données>/pki`. */
const Files = {
  caKey: 'ca.key.pem',
  caCert: 'ca.crt.pem',
  serverKey: 'server.key.pem',
  serverCert: 'server.crt.pem',
} as const;

/**
 * Autorité de certification locale (ECDSA P-256) et certificats du serveur et des agents. La clé de l'autorité
 * reste dans un fichier du dossier de données, jamais en base ; sur Windows, ses droits d'accès sont fixés par
 * l'installateur du serveur (Administrateurs et compte du service).
 */
export class PkiService {
  private serverKeyPem = '';
  private serverCertificate!: x509.X509Certificate;
  private serverNames: ServerNames = { dns: [], ip: [] };

  private constructor(
    private readonly directory: string,
    private readonly authorityKey: webcrypto.CryptoKey,
    readonly authority: x509.X509Certificate,
    private readonly now: () => Date,
  ) {}

  /** Ouvre l'autorité locale ; la crée au premier démarrage. Émet ou réémet le certificat serveur si nécessaire. */
  static async open(
    dataDirectory: string,
    now: () => Date,
    names: () => ServerNames = currentServerNames,
  ): Promise<PkiService> {
    const directory = join(dataDirectory, 'pki');
    mkdirSync(directory, { recursive: true });
    const keyPath = join(directory, Files.caKey);
    const certPath = join(directory, Files.caCert);

    let authorityKey: webcrypto.CryptoKey;
    let authority: x509.X509Certificate;
    if (existsSync(keyPath) && existsSync(certPath)) {
      authorityKey = await importPrivateKey(readFileSync(keyPath, 'utf8'));
      authority = new x509.X509Certificate(readFileSync(certPath, 'utf8'));
    } else if (existsSync(keyPath) || existsSync(certPath)) {
      throw new Error(
        `Autorité locale incomplète dans ${directory} : restaurer les deux fichiers ou les supprimer tous les deux.`,
      );
    } else {
      const keys = await webcrypto.subtle.generateKey(EC_ALGORITHM, true, ['sign', 'verify']);
      const start = now();
      authority = await x509.X509CertificateGenerator.createSelfSigned({
        serialNumber: serialNumber(),
        name: `CN=PC Sentinel - Autorite locale ${start.toISOString().slice(0, 10)}, O=PC Sentinel`,
        notBefore: new Date(start.getTime() - DAY_MS),
        notAfter: new Date(start.getTime() + Validity.authorityYears * 365 * DAY_MS),
        keys,
        signingAlgorithm: SIGNING_ALGORITHM,
        extensions: [
          new x509.BasicConstraintsExtension(true, 0, true),
          new x509.KeyUsagesExtension(
            x509.KeyUsageFlags.keyCertSign | x509.KeyUsageFlags.cRLSign,
            true,
          ),
          await x509.SubjectKeyIdentifierExtension.create(keys.publicKey),
        ],
      });
      writeSecret(keyPath, await exportPrivateKey(keys.privateKey));
      writeAtomically(certPath, authority.toString('pem') + '\n');
      authorityKey = await importPrivateKey(readFileSync(keyPath, 'utf8'));
    }

    const service = new PkiService(directory, authorityKey, authority, now);
    await service.ensureServerCertificate(names());
    return service;
  }

  /** Empreinte SHA-256 de l'autorité (hexadécimal majuscule) : c'est celle que l'on communique aux agents. */
  get authorityFingerprint(): string {
    return fingerprintOf(this.authority).toString('hex').toUpperCase();
  }

  /** Empreinte SHA-256 du certificat serveur en vigueur. */
  get serverFingerprint(): string {
    return fingerprintOf(this.serverCertificate).toString('hex').toUpperCase();
  }

  /** Certificat de l'autorité (PEM). */
  get authorityPem(): string {
    return this.authority.toString('pem') + '\n';
  }

  get serverCertificateNotAfter(): Date {
    return this.serverCertificate.notAfter;
  }

  get coveredNames(): ServerNames {
    return this.serverNames;
  }

  /** Éléments TLS du point d'accès des agents. */
  tlsMaterial(): TlsMaterial {
    return {
      key: this.serverKeyPem,
      cert: this.serverCertificate.toString('pem') + '\n' + this.authorityPem,
      ca: this.authorityPem,
    };
  }

  /**
   * Réémet le certificat serveur s'il manque, expire dans moins de 30 jours ou ne couvre pas un nom ou une adresse
   * actuels. Retourne `true` si un nouveau certificat a été émis (à recharger dans le serveur TLS).
   */
  async ensureServerCertificate(names: ServerNames): Promise<boolean> {
    const keyPath = join(this.directory, Files.serverKey);
    const certPath = join(this.directory, Files.serverCert);
    if (existsSync(keyPath) && existsSync(certPath)) {
      try {
        const certificate = new x509.X509Certificate(readFileSync(certPath, 'utf8'));
        const covered = coveredBy(certificate);
        const fresh =
          certificate.notAfter.getTime() - this.now().getTime() >
          Validity.serverRenewalDays * DAY_MS;
        const issuedByAuthority = certificate.issuer === this.authority.subject;
        const complete =
          names.dns.every((name) => covered.dns.includes(name)) &&
          names.ip.every((address) => covered.ip.includes(address));
        if (
          fresh &&
          issuedByAuthority &&
          complete &&
          (await certificate.verify({ publicKey: this.authority.publicKey }))
        ) {
          this.serverKeyPem = readFileSync(keyPath, 'utf8');
          this.serverCertificate = certificate;
          this.serverNames = covered;
          return false;
        }
      } catch {
        // Fichier illisible : réémission ci-dessous.
      }
    }

    const keys = await webcrypto.subtle.generateKey(EC_ALGORITHM, true, ['sign', 'verify']);
    const start = this.now();
    const certificate = await x509.X509CertificateGenerator.create({
      serialNumber: serialNumber(),
      subject: `CN=${names.dns.find((name) => name !== 'localhost') ?? 'localhost'}, O=PC Sentinel`,
      issuer: this.authority.subject,
      notBefore: new Date(start.getTime() - Validity.serverBackdateMs),
      notAfter: new Date(start.getTime() + Validity.serverDays * DAY_MS),
      publicKey: keys.publicKey,
      signingKey: this.authorityKey,
      signingAlgorithm: SIGNING_ALGORITHM,
      extensions: [
        new x509.BasicConstraintsExtension(false, undefined, true),
        new x509.KeyUsagesExtension(x509.KeyUsageFlags.digitalSignature, true),
        new x509.ExtendedKeyUsageExtension([OID_SERVER_AUTH], false),
        new x509.SubjectAlternativeNameExtension([
          ...names.dns.map((value) => ({ type: 'dns' as const, value })),
          ...names.ip.map((value) => ({ type: 'ip' as const, value })),
        ]),
        await x509.SubjectKeyIdentifierExtension.create(keys.publicKey),
        await x509.AuthorityKeyIdentifierExtension.create(this.authority.publicKey),
      ],
    });
    const keyPem = await exportPrivateKey(keys.privateKey);
    writeSecret(keyPath, keyPem);
    writeAtomically(certPath, certificate.toString('pem') + '\n');
    this.serverKeyPem = keyPem;
    this.serverCertificate = certificate;
    this.serverNames = { dns: [...names.dns], ip: [...names.ip] };
    return true;
  }

  /** Lit et vérifie une demande PKCS#10 : signature valide, clé ECDSA P-256, signature SHA-256. */
  async verifyCertificateRequest(pem: string): Promise<VerifiedCertificateRequest> {
    let request: x509.Pkcs10CertificateRequest;
    try {
      request = new x509.Pkcs10CertificateRequest(pem);
    } catch {
      throw Problems.certificateRequestInvalid('Demande PKCS#10 illisible.');
    }
    const algorithm = request.publicKey.algorithm as { name?: string; namedCurve?: string };
    if (algorithm.name !== 'ECDSA' || algorithm.namedCurve !== 'P-256') {
      throw Problems.certificateRequestInvalid('Clé ECDSA P-256 exigée.');
    }
    const hash = (request.signatureAlgorithm as { hash?: { name?: string } }).hash?.name;
    if (hash !== 'SHA-256') {
      throw Problems.certificateRequestInvalid('Signature SHA-256 exigée.');
    }
    const valid = await request.verify().catch(() => false);
    if (!valid) {
      throw Problems.certificateRequestInvalid('Signature de la demande invalide.');
    }
    const spki = Buffer.from(request.publicKey.rawData);
    return { spki, keyDigest: createHash('sha256').update(spki).digest() };
  }

  /** Émet le certificat d'une installation : 120 jours, sujet = identifiant d'installation, usage client. */
  async issueAgentCertificate(spki: Buffer, installationId: string): Promise<IssuedCertificate> {
    const publicKey = new x509.PublicKey(spki);
    const start = this.now();
    const certificate = await x509.X509CertificateGenerator.create({
      serialNumber: serialNumber(),
      subject: `CN=${installationId}`,
      issuer: this.authority.subject,
      notBefore: new Date(start.getTime() - Validity.backdateMs),
      notAfter: new Date(start.getTime() + Validity.agentDays * DAY_MS),
      publicKey,
      signingKey: this.authorityKey,
      signingAlgorithm: SIGNING_ALGORITHM,
      extensions: [
        new x509.BasicConstraintsExtension(false, undefined, true),
        new x509.KeyUsagesExtension(x509.KeyUsageFlags.digitalSignature, true),
        new x509.ExtendedKeyUsageExtension([OID_CLIENT_AUTH], false),
        await x509.SubjectKeyIdentifierExtension.create(publicKey),
        await x509.AuthorityKeyIdentifierExtension.create(this.authority.publicKey),
      ],
    });
    const pem = certificate.toString('pem') + '\n';
    return {
      pem,
      chainPem: pem + this.authorityPem,
      fingerprint: fingerprintOf(certificate),
      notBefore: certificate.notBefore,
      notAfter: certificate.notAfter,
    };
  }

  /** Chaîne de réponse pour un certificat déjà émis (reprise d'enrôlement). */
  chainOf(pem: string): string {
    return pem + this.authorityPem;
  }

  /**
   * Vérifie la preuve de reprise (E1) : signature ECDSA P-256 / SHA-256 au format IEEE P1363 du texte
   * « PCS-ENROLLMENT-RESUME-V1\n{requestId}\n{challenge}\n{empreinte} », l'empreinte étant celle de l'autorité
   * ou celle du certificat serveur en vigueur (les deux ancres qu'un agent peut avoir reçues).
   */
  verifyResumeProof(spki: Buffer, requestId: string, challenge: string, proof: Buffer): boolean {
    const key = createPublicKey({ key: spki, format: 'der', type: 'spki' });
    return [this.authorityFingerprint, this.serverFingerprint].some((anchor) =>
      verifySignature(
        'sha256',
        Buffer.from(`PCS-ENROLLMENT-RESUME-V1\n${requestId}\n${challenge}\n${anchor}`, 'utf8'),
        { key, dsaEncoding: 'ieee-p1363' },
        proof,
      ),
    );
  }
}

/** SHA-256 du DER d'un certificat. */
export function fingerprintOf(certificate: x509.X509Certificate): Buffer {
  return createHash('sha256').update(Buffer.from(certificate.rawData)).digest();
}

function coveredBy(certificate: x509.X509Certificate): ServerNames {
  const extension = certificate.getExtension(x509.SubjectAlternativeNameExtension);
  const names = extension?.names.toJSON() ?? [];
  return {
    dns: names.filter((name) => name.type === 'dns').map((name) => name.value.toLowerCase()),
    ip: names.filter((name) => name.type === 'ip').map((name) => name.value),
  };
}

function serialNumber(): string {
  const bytes = randomBytes(16);
  bytes[0] = (bytes[0] ?? 0) & 0x7f;
  return bytes.toString('hex');
}

async function exportPrivateKey(key: webcrypto.CryptoKey): Promise<string> {
  const der = Buffer.from(await webcrypto.subtle.exportKey('pkcs8', key));
  const lines = der.toString('base64').match(/.{1,64}/g) ?? [];
  return `-----BEGIN PRIVATE KEY-----\n${lines.join('\n')}\n-----END PRIVATE KEY-----\n`;
}

async function importPrivateKey(pem: string): Promise<webcrypto.CryptoKey> {
  const body = pem
    .replace('-----BEGIN PRIVATE KEY-----', '')
    .replace('-----END PRIVATE KEY-----', '')
    .replace(/\s+/g, '');
  return webcrypto.subtle.importKey('pkcs8', Buffer.from(body, 'base64'), EC_ALGORITHM, false, [
    'sign',
  ]);
}

function writeAtomically(path: string, content: string, mode = 0o644): void {
  const temporary = `${path}.${process.pid}.tmp`;
  writeFileSync(temporary, content, { encoding: 'utf8', mode });
  renameSync(temporary, path);
}

function writeSecret(path: string, content: string): void {
  writeAtomically(path, content, 0o600);
}
