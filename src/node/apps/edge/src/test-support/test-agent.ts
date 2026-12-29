import 'reflect-metadata';
import { webcrypto } from 'node:crypto';
import { Agent, request as httpsRequest } from 'node:https';
import { request as httpRequest } from 'node:http';
import * as x509 from '@peculiar/x509';

x509.cryptoProvider.set(webcrypto as unknown as Crypto);

const EC = { name: 'ECDSA', namedCurve: 'P-256' } as const;
const SIGN = { name: 'ECDSA', hash: 'SHA-256' } as const;

/** Réponse HTTP lue par les tests. */
export interface TestResponse {
  status: number;
  headers: Record<string, string | string[] | undefined>;
  body: unknown;
}

/** Clé d'agent simulée par les tests (le test de bout en bout utilise le vrai agent .NET). */
export class TestKey {
  private constructor(
    readonly keys: webcrypto.CryptoKeyPair,
    readonly privateKeyPem: string,
  ) {}

  static async create(): Promise<TestKey> {
    const keys = await webcrypto.subtle.generateKey(EC, true, ['sign', 'verify']);
    const der = Buffer.from(await webcrypto.subtle.exportKey('pkcs8', keys.privateKey));
    const pem = `-----BEGIN PRIVATE KEY-----\n${der
      .toString('base64')
      .match(/.{1,64}/g)
      ?.join('\n')}\n-----END PRIVATE KEY-----\n`;
    return new TestKey(keys, pem);
  }

  /** Demande PKCS#10 signée (le sujet est ignoré par le serveur). */
  async certificateRequest(subject: string): Promise<string> {
    const csr = await x509.Pkcs10CertificateRequestGenerator.create({
      name: `CN=${subject}`,
      keys: this.keys,
      signingAlgorithm: SIGN,
    });
    return csr.toString('pem');
  }

  /** Signature ECDSA P-256 / SHA-256 au format IEEE P1363, en base64url. */
  async sign(text: string): Promise<string> {
    const signature = await webcrypto.subtle.sign(
      SIGN,
      this.keys.privateKey,
      Buffer.from(text, 'utf8'),
    );
    return Buffer.from(signature).toString('base64url');
  }
}

/** Identité TLS du client : certificat (chaîne) et clé. */
export interface ClientIdentity {
  cert: string;
  key: string;
}

/** Requête HTTPS vers le point d'accès des agents, vérifiant le serveur par l'autorité locale. */
export function agentRequest(
  port: number,
  method: string,
  path: string,
  options: {
    ca: string;
    body?: unknown;
    identity?: ClientIdentity;
    agent?: Agent;
    rawBody?: string;
    headers?: Record<string, string>;
  },
): Promise<TestResponse> {
  return new Promise((resolve, reject) => {
    const payload =
      options.rawBody ?? (options.body === undefined ? undefined : JSON.stringify(options.body));
    const request = httpsRequest(
      {
        host: '127.0.0.1',
        port,
        method,
        path,
        ca: options.ca,
        cert: options.identity?.cert,
        key: options.identity?.key,
        agent: options.agent ?? false,
        headers: {
          Accept: 'application/json, application/problem+json',
          'User-Agent': 'PcSentinel-Agent/0.4.11-test',
          ...(payload === undefined ? {} : { 'Content-Type': 'application/json; charset=utf-8' }),
          ...options.headers,
        },
      },
      (response) => collect(response, resolve, reject),
    );
    request.on('error', reject);
    request.end(payload);
  });
}

/** Requête vers l'API d'administration locale. */
export function adminRequest(
  port: number,
  method: string,
  path: string,
  token: string | undefined,
  body?: unknown,
  extraHeaders: Readonly<Record<string, string>> = {},
): Promise<TestResponse> {
  return new Promise((resolve, reject) => {
    const payload = body === undefined ? undefined : JSON.stringify(body);
    const request = httpRequest(
      {
        host: '127.0.0.1',
        port,
        method,
        path,
        agent: false,
        headers: {
          ...(token === undefined ? {} : { Authorization: `Bearer ${token}` }),
          ...(payload === undefined ? {} : { 'Content-Type': 'application/json' }),
          ...extraHeaders,
        },
      },
      (response) => collect(response, resolve, reject),
    );
    request.on('error', reject);
    request.end(payload);
  });
}

function collect(
  response: import('node:http').IncomingMessage,
  resolve: (value: TestResponse) => void,
  reject: (reason: unknown) => void,
): void {
  const chunks: Buffer[] = [];
  response.on('data', (chunk: Buffer) => chunks.push(chunk));
  response.on('error', reject);
  response.on('end', () => {
    const text = Buffer.concat(chunks).toString('utf8');
    resolve({ status: response.statusCode ?? 0, headers: response.headers, body: parseBody(text) });
  });
}

function parseBody(text: string): unknown {
  if (text.length === 0) {
    return undefined;
  }
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}

/** Autorité étrangère : pour vérifier qu'un certificat non émis par le serveur est refusé. */
export async function foreignIdentity(subject: string): Promise<ClientIdentity> {
  const caKeys = await webcrypto.subtle.generateKey(EC, true, ['sign', 'verify']);
  const authority = await x509.X509CertificateGenerator.createSelfSigned({
    name: 'CN=Autorite etrangere',
    keys: caKeys,
    signingAlgorithm: SIGN,
    extensions: [new x509.BasicConstraintsExtension(true, 0, true)],
  });
  const key = await TestKey.create();
  const certificate = await x509.X509CertificateGenerator.create({
    subject: `CN=${subject}`,
    issuer: authority.subject,
    publicKey: key.keys.publicKey,
    signingKey: caKeys.privateKey,
    signingAlgorithm: SIGN,
    extensions: [new x509.ExtendedKeyUsageExtension(['1.3.6.1.5.5.7.3.2'])],
  });
  return { cert: certificate.toString('pem'), key: key.privateKeyPem };
}

/** Lit un certificat PEM (premier de la chaîne). */
export function firstCertificate(chainPem: string): x509.X509Certificate {
  return new x509.X509Certificate(
    chainPem.split('-----END CERTIFICATE-----')[0] + '-----END CERTIFICATE-----',
  );
}
