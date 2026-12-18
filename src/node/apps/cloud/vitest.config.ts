import swc from 'unplugin-swc';
import { defineConfig } from 'vitest/config';

// SWC produit les métadonnées de décorateurs nécessaires à l'injection de dépendances NestJS.
export default defineConfig({
  plugins: [swc.vite()],
  test: {
    include: ['src/**/*.spec.ts'],
  },
});
