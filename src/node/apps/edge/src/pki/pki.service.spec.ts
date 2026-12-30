import 'reflect-metadata';
import {
  X509Certificate as NodeX509Certificate,
  createHash,
  generateKeyPairSync,
} from 'node:crypto';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import * as x509 from '@peculiar/x509';
import { afterEach, describe, expect, it } from 'vitest';
import { ProblemException } from '../common/problem';
import { TestKey, firstCertificate } from '../test-support/test-agent';
import { PkiService, Validity } from './pki.service';

const NAMES = () => ({ dns: ['localhost', 'poste-serveur'], ip: ['127.0.0.1', '192.168.1.10'] });
const DAY = 86_400_000;

describe('PkiService', () => {
  const directories: string[] = [];
  afterEach(() => {
    for (const directory of directories.splice(0)) {
      rmSync(directory, { recursive: true, force: true });
    }
  });

  function dataDirectory(): string {
    const directory = mkdtempSync(join(tmpdir(), 'dts-edge-pki-'));
    directories.push(directory);
    return directory;
  }

  it('crée l’autorité au premier démarrage puis la relit sans la changer', async () => {
    const directory = dataDirectory();
    const first = await PkiService.open(directory, () => new Date(), NAMES);
    const second = await PkiService.open(directory, () => new Date(), NAMES);
    expect(second.authorityFingerprint).toBe(first.authorityFingerprint);
    expect(second.serverFingerprint).toBe(first.serverFingerprint);
    expect(first.authorityFingerprint).toMatch(/^[0-9A-F]{64}$/);

    const authority = new NodeX509Certificate(first.authorityPem);
    expect(authority.ca).toBe(true);
    const lifetime =
      new Date(authority.validTo).getTime() - new Date(authority.validFrom).getTime();
    expect(lifetime).toBeGreaterThan((Validity.authorityYears * 365 - 1) * DAY);
  });

  it('émet un certificat serveur couvrant le nom et les adresses du réseau local, chaîne complète', async () => {
    const pki = await PkiService.open(dataDirectory(), () => new Date(), NAMES);
    const material = pki.tlsMaterial();
    expect(material.cert.match(/BEGIN CERTIFICATE/g)).toHaveLength(2);
    const server = new NodeX509Certificate(material.cert);
    expect(server.subjectAltName).toContain('DNS:poste-serveur');
    expect(server.subjectAltName).toContain('IP Address:192.168.1.10');
    expect(server.checkIssued(new NodeX509Certificate(pki.authorityPem))).toBe(true);
    expect(server.keyUsage).toContain('1.3.6.1.5.5.7.3.1');
    // Antidaté d'un jour : un agent dont l'horloge retarde accepte quand même le serveur.
    expect(Date.now() - new Date(server.validFrom).getTime()).toBeGreaterThanOrEqual(DAY - 60_000);
  });

  it('réémet le certificat serveur quand une nouvelle adresse apparaît, sans changer l’autorité', async () => {
    const pki = await PkiService.open(dataDirectory(), () => new Date(), NAMES);
    const before = pki.serverFingerprint;
    expect(await pki.ensureServerCertificate(NAMES())).toBe(false);
    expect(
      await pki.ensureServerCertificate({ dns: ['localhost'], ip: ['127.0.0.1', '10.0.0.5'] }),
    ).toBe(true);
    expect(pki.serverFingerprint).not.toBe(before);
    expect(pki.coveredNames.ip).toContain('10.0.0.5');
  });

  it('émet un certificat d’agent de 120 jours, sujet imposé, usage client', async () => {
    const pki = await PkiService.open(dataDirectory(), () => new Date(), NAMES);
    const key = await TestKey.create();
    const verified = await pki.verifyCertificateRequest(
      await key.certificateRequest('sujet-ignore'),
    );
    const issued = await pki.issueAgentCertificate(
      verified.spki,
      '0190f1a2-0000-7000-8000-000000000001',
    );
    const certificate = firstCertificate(issued.chainPem);
    expect(certificate.subject).toBe('CN=0190f1a2-0000-7000-8000-000000000001');
    expect(issued.notAfter.getTime() - issued.notBefore.getTime()).toBe(
      Validity.agentDays * DAY + Validity.backdateMs,
    );
    expect(certificate.getExtension(x509.ExtendedKeyUsageExtension)?.usages).toEqual([
      '1.3.6.1.5.5.7.3.2',
    ]);
    expect(await certificate.verify({ publicKey: pki.authority.publicKey })).toBe(true);
    expect(
      issued.fingerprint.equals(
        createHash('sha256').update(Buffer.from(certificate.rawData)).digest(),
      ),
    ).toBe(true);
  });

  it('refuse une demande illisible, une clé RSA ou une signature altérée', async () => {
    const pki = await PkiService.open(dataDirectory(), () => new Date(), NAMES);
    await expect(pki.verifyCertificateRequest('pas une demande')).rejects.toBeInstanceOf(
      ProblemException,
    );

    const rsa = await crypto.subtle.generateKey(
      {
        name: 'RSASSA-PKCS1-v1_5',
        modulusLength: 2048,
        publicExponent: new Uint8Array([1, 0, 1]),
        hash: 'SHA-256',
      },
      true,
      ['sign', 'verify'],
    );
    const rsaRequest = await x509.Pkcs10CertificateRequestGenerator.create({
      name: 'CN=rsa',
      keys: rsa,
      signingAlgorithm: { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-256' },
    });
    await expect(pki.verifyCertificateRequest(rsaRequest.toString('pem'))).rejects.toMatchObject({
      code: 'CSR_INVALID',
    });

    const key = await TestKey.create();
    const request = new x509.Pkcs10CertificateRequest(await key.certificateRequest('x'));
    const raw = Buffer.from(request.rawData);
    raw[raw.length - 5] = (raw[raw.length - 5] ?? 0) ^ 0xff;
    const tampered = new x509.Pkcs10CertificateRequest(raw).toString('pem');
    await expect(pki.verifyCertificateRequest(tampered)).rejects.toMatchObject({
      code: 'CSR_INVALID',
    });
  });

  it('vérifie la preuve de reprise avec l’empreinte de l’autorité ou celle du certificat serveur', async () => {
    const pki = await PkiService.open(dataDirectory(), () => new Date(), NAMES);
    const key = await TestKey.create();
    const { spki } = await pki.verifyCertificateRequest(await key.certificateRequest('x'));
    const requestId = '0190f1a2-0000-7000-8000-000000000002';
    const challenge = 'A'.repeat(43);
    for (const anchor of [pki.authorityFingerprint, pki.serverFingerprint]) {
      const proof = await key.sign(
        `DTS-ENROLLMENT-RESUME-V1\n${requestId}\n${challenge}\n${anchor}`,
      );
      expect(
        pki.verifyResumeProof(spki, requestId, challenge, Buffer.from(proof, 'base64url')),
      ).toBe(true);
    }
    const wrong = await key.sign(
      `DTS-ENROLLMENT-RESUME-V1\n${requestId}\n${challenge}\n${'0'.repeat(64)}`,
    );
    expect(pki.verifyResumeProof(spki, requestId, challenge, Buffer.from(wrong, 'base64url'))).toBe(
      false,
    );
    const other = generateKeyPairSync('ec', { namedCurve: 'P-256' }).publicKey.export({
      type: 'spki',
      format: 'der',
    });
    const proof = await key.sign(
      `DTS-ENROLLMENT-RESUME-V1\n${requestId}\n${challenge}\n${pki.authorityFingerprint}`,
    );
    expect(
      pki.verifyResumeProof(other, requestId, challenge, Buffer.from(proof, 'base64url')),
    ).toBe(false);
  });
});
