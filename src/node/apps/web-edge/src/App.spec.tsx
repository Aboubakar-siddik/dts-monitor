import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { App } from './App';

describe('App', () => {
  it("affiche le titre de l'application", () => {
    expect(renderToStaticMarkup(<App />)).toContain('PC Sentinel — Tableau de bord du site');
  });
});
