import { routes } from './app.routes';

describe('routes', () => {
  it('lazy-loads every page and falls back to the overview', async () => {
    const paths = routes.map(r => r.path);
    expect(paths).toEqual(['', 'invoices', 'payments', 'audit', '**']);
    expect(routes.at(-1)!.redirectTo).toBe('');

    for (const r of routes.filter(r => r.loadComponent)) {
      await expect(r.loadComponent!()).resolves.toBeDefined();
    }
  });
});
