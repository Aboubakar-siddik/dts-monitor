// DTS Monitor — préparation du paquet du serveur local pour l'installateur Windows (ADR 0012, G5).
//
// Produit <sortie>/node (node.exe officiel vérifié + licence) et <sortie>/app (serveur compilé, dépendances de
// production, contrat, migrations). Usage : node tools/edge/prepare-edge-payload.mjs [--output <dossier>]
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { cpSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

/** Version de Node embarquée et empreinte publiée par nodejs.org (SHASUMS256.txt de la version). */
const NODE_VERSION = '26.15.1';
const NODE_ARCHIVE = `node-v${NODE_VERSION}-win-x64.zip`;
const NODE_SHA256 = 'd2547f11d5f9b9d227c73ae32ce7c47ea9acfdf1fe77421268909c5e0c37de1e';
const NODE_BASE_URL = `https://nodejs.org/dist/v${NODE_VERSION}/`;

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const outputIndex = process.argv.indexOf('--output');
const output = resolve(
  outputIndex >= 0 ? process.argv[outputIndex + 1] : join(root, 'artifacts', 'edge-payload'),
);
const cache = join(root, 'artifacts', 'cache');

function step(message) {
  console.log(`[paquet serveur] ${message}`);
}

// npm est lancé par le Node courant (npm-cli.js), sans interpréteur de commandes : arguments jamais concaténés.
const NPM_CLI = [
  process.env.npm_execpath,
  join(dirname(process.execPath), 'node_modules', 'npm', 'bin', 'npm-cli.js'),
].find(
  (candidate) => candidate !== undefined && candidate.endsWith('.js') && existsSync(candidate),
);

function run(command, args, options = {}) {
  if (command === 'npm') {
    if (NPM_CLI === undefined) {
      throw new Error('npm-cli.js introuvable à côté de Node.');
    }
    return run(process.execPath, [NPM_CLI, ...args], options);
  }
  const result = spawnSync(command, args, { stdio: 'inherit', shell: false, ...options });
  if (result.status !== 0) {
    throw new Error(`Échec : ${command} ${args.join(' ')} (code ${result.status}).`);
  }
}

function sha256(path) {
  return createHash('sha256').update(readFileSync(path)).digest('hex');
}

async function download(url, path) {
  const response = await fetch(url);
  if (!response.ok) {
    throw new Error(`Téléchargement impossible : ${url} (HTTP ${response.status}).`);
  }
  writeFileSync(path, Buffer.from(await response.arrayBuffer()));
}

async function prepareNode(target) {
  mkdirSync(cache, { recursive: true });
  const archive = join(cache, NODE_ARCHIVE);
  if (!existsSync(archive) || sha256(archive) !== NODE_SHA256) {
    step(`téléchargement de ${NODE_ARCHIVE}`);
    await download(NODE_BASE_URL + NODE_ARCHIVE, archive);
  }
  // Double contrôle : empreinte figée dans ce script et liste officielle publiée avec la version.
  const sums = join(cache, `SHASUMS256-v${NODE_VERSION}.txt`);
  if (!existsSync(sums)) {
    await download(NODE_BASE_URL + 'SHASUMS256.txt', sums);
  }
  const published = readFileSync(sums, 'utf8');
  const line = published.split('\n').find((entry) => entry.trim().endsWith(`  ${NODE_ARCHIVE}`));
  const actual = sha256(archive);
  if (actual !== NODE_SHA256 || line?.split(/\s+/)[0] !== NODE_SHA256) {
    throw new Error(`Empreinte de ${NODE_ARCHIVE} non conforme (${actual}).`);
  }
  step(`Node ${NODE_VERSION} vérifié (SHA-256 ${actual})`);
  const extracted = join(cache, `node-v${NODE_VERSION}-win-x64`);
  rmSync(extracted, { recursive: true, force: true });
  run('tar', [
    '-xf',
    archive,
    '-C',
    cache,
    `node-v${NODE_VERSION}-win-x64/node.exe`,
    `node-v${NODE_VERSION}-win-x64/LICENSE`,
  ]);
  mkdirSync(target, { recursive: true });
  cpSync(join(extracted, 'node.exe'), join(target, 'node.exe'));
  cpSync(join(extracted, 'LICENSE'), join(target, 'LICENSE.txt'));
  return actual;
}

function prepareApplication(target) {
  const edge = join(root, 'src', 'node', 'apps', 'edge');
  step('compilation du serveur');
  rmSync(join(edge, 'dist'), { recursive: true, force: true });
  run('npm', ['run', 'build', '--workspace', '@dts-monitor/edge'], { cwd: root });

  const manifest = JSON.parse(readFileSync(join(edge, 'package.json'), 'utf8'));
  mkdirSync(target, { recursive: true });
  cpSync(join(edge, 'dist'), join(target, 'dist'), { recursive: true });
  cpSync(join(root, 'database', 'edge', 'migrations'), join(target, 'resources', 'migrations'), {
    recursive: true,
    filter: (source) => !source.endsWith('.md'),
  });
  cpSync(
    join(root, 'contracts', 'openapi', 'dts-monitor.openapi.json'),
    join(target, 'resources', 'dts-monitor.openapi.json'),
  );
  writeFileSync(
    join(target, 'package.json'),
    JSON.stringify(
      {
        name: manifest.name,
        version: manifest.version,
        private: true,
        type: 'commonjs',
        main: 'dist/main-api.js',
        dependencies: manifest.dependencies,
      },
      null,
      2,
    ) + '\n',
  );
  step('installation des dépendances de production');
  run('npm', ['install', '--omit=dev', '--ignore-scripts', '--no-fund', '--no-audit'], {
    cwd: target,
  });
  step('audit de sécurité des dépendances de production');
  run('npm', ['audit', '--omit=dev', '--audit-level=high'], { cwd: target });
  return manifest.version;
}

async function main() {
  rmSync(output, { recursive: true, force: true });
  const nodeSha = await prepareNode(join(output, 'node'));
  const edgeVersion = prepareApplication(join(output, 'app'));

  step('contrôle de chargement avec le Node embarqué');
  run(
    join(output, 'node', 'node.exe'),
    ['-e', "require('./dist/edge-server.js'); console.log('chargement OK')"],
    {
      cwd: join(output, 'app'),
    },
  );

  writeFileSync(
    join(output, 'payload.json'),
    JSON.stringify({ edgeVersion, node: { version: NODE_VERSION, sha256: nodeSha } }, null, 2) +
      '\n',
  );
  step(`paquet prêt : ${output}`);
}

main().catch((error) => {
  console.error(`[paquet serveur] ${error.message}`);
  process.exit(1);
});
