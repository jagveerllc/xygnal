import { Workspaces } from '@jagveerllc/platform/shell';
import { Portfolio } from '@/portfolio';

/** For tests: a `Portfolio` of these parts. Its lists are the real ones, read with the `get` among the parts. */
export function testPortfolio<T extends object>(parts: T) {
  const lists: Pick<Portfolio, 'all' | 'pages'> = Object.create(Portfolio.prototype);
  return Object.assign(lists, parts);
}

/** An answer with nothing in it, for a list that comes in pages and for one that doesn't. */
export const nothing = () => Object.assign([] as unknown[], { items: [] as unknown[] });

/** For tests: opens a workspace whose plan includes AI. */
export function withAi(workspaces: Workspaces) {
  workspaces.setWorkspaces([
    {
      id: 'acme',
      externalId: 'ws_acme',
      slug: 'acme',
      name: 'Acme',
      kind: 'Team',
      role: 'Owner',
      entitlements: { tier: 'team', features: ['ai'], limits: {}, included: true },
    },
  ]);
  workspaces.select('acme');
}
