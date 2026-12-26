import { Routes } from '@angular/router';
import { instanceRoutes } from '@jagveerllc/platform/shell';
import { testConfig } from '@jagveerllc/platform/testing';
import { pages, routes } from './app.routes';

function page(path: string, features: Record<string, boolean>) {
  const { customization } = testConfig({ customization: { features } });
  const all = (list: Routes): Routes =>
    list.flatMap((route) => [route, ...all(route.children ?? [])]);
  return all(instanceRoutes(routes, customization, pages)).find((route) => route.path === path);
}

describe('Direct links to assistant tools', () => {
  it('disables the API key page independently of assistant connections', () => {
    const features = { apiKeys: false, connectors: true };
    expect(page('settings/api-keys', features)?.title).toBe('Unavailable');
    expect(page('connect', features)?.loadComponent).toBeDefined();
  });

  it('keeps API keys available when assistant connections are disabled', () => {
    const features = { apiKeys: true, connectors: false };
    expect(page('settings/api-keys', features)?.loadComponent).toBeDefined();
    expect(page('connect', features)?.title).toBe('Unavailable');
  });
});
