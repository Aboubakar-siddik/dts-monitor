import { existsSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';

/**
 * Localise une ressource livrée avec le serveur : d'abord dans le dossier `resources` de la distribution
 * (`<app>/resources`, à côté de `<app>/dist`), puis en remontant l'arborescence jusqu'au dépôt (développement, tests).
 * @param packagedName chemin relatif au dossier `resources` de la distribution
 * @param repositoryPath chemin relatif à la racine du dépôt
 */
export function locateResource(packagedName: string, repositoryPath: string): string {
  const packaged = resolve(__dirname, '..', '..', 'resources', packagedName);
  if (existsSync(packaged)) {
    return packaged;
  }
  let directory = resolve(__dirname);
  for (;;) {
    const candidate = join(directory, repositoryPath);
    if (existsSync(candidate)) {
      return candidate;
    }
    const parent = dirname(directory);
    if (parent === directory) {
      throw new Error(`Ressource introuvable : ${packagedName} (${repositoryPath}).`);
    }
    directory = parent;
  }
}
