// Analyse statique des espaces de travail TypeScript de PC Sentinel.
import js from '@eslint/js';
import globals from 'globals';
import reactHooks from 'eslint-plugin-react-hooks';
import tseslint from 'typescript-eslint';

export default tseslint.config(
  {
    ignores: [
      '**/dist/**',
      '**/node_modules/**',
      '**/generated/**',
      'docs/**',
      'src/windows/**',
      'tests/windows/**',
      '**/bin/**',
      '**/obj/**',
    ],
  },
  js.configs.recommended,
  ...tseslint.configs.recommended,
  {
    files: [
      'src/node/apps/edge/**/*.ts',
      'src/node/apps/cloud/**/*.ts',
      'src/node/packages/**/*.ts',
      'tests/contract/**/*.ts',
      '*.mjs',
      'tools/**/*.mjs',
    ],
    languageOptions: { globals: globals.node },
  },
  {
    files: ['src/node/apps/web-*/**/*.{ts,tsx}'],
    languageOptions: { globals: globals.browser },
    plugins: { 'react-hooks': reactHooks },
    rules: reactHooks.configs.recommended.rules,
  },
);
