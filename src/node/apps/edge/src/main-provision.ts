import { type ProvisionRequest, provision } from './provision/provision';

/**
 * Préparation de la base, appelée par le gestionnaire graphique avec le Node embarqué : demande JSON lue sur l'entrée
 * standard (les mots de passe ne passent ni par la ligne de commande ni par l'environnement), résultat JSON écrit
 * sur la sortie standard. Code de sortie 0 si la base est prête, 1 sinon.
 */
async function main(): Promise<void> {
  const chunks: Buffer[] = [];
  for await (const chunk of process.stdin) {
    chunks.push(chunk as Buffer);
    if (chunks.reduce((total, part) => total + part.length, 0) > 64 * 1024) {
      break;
    }
  }
  let request: ProvisionRequest;
  try {
    request = JSON.parse(Buffer.concat(chunks).toString('utf8')) as ProvisionRequest;
  } catch {
    process.stdout.write(
      JSON.stringify({ ok: false, code: 'INVALID_REQUEST', message: 'Demande illisible.' }) + '\n',
    );
    process.exitCode = 1;
    return;
  }
  const result = await provision(request);
  process.stdout.write(JSON.stringify(result) + '\n');
  process.exitCode = result.ok ? 0 : 1;
}

void main();
