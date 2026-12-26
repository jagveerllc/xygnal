import { Routes } from '@angular/router';
import { authGuard } from '@jagveerllc/platform/auth';
import { settingsPages, workspaceSettingsPages } from '@jagveerllc/platform/settings';
import {
  RoutePolicy,
  WorkspaceHomePage,
  notFoundRoute,
  signInRoutes,
  workspaceGuard,
  workspaceHomeGuard,
} from '@jagveerllc/platform/shell';
import { unsavedChangesGuard } from '@jagveerllc/platform/ui';
import { captureGuard } from './features/discovery/capture';
import { MainLayout } from './main-layout';

/** What an instance may open first, and which of its features turns off which page. */
export const pages: RoutePolicy = {
  workspace: true,
  destinations: ['today', 'explore', 'actions', 'campaigns'],
  features: { 'settings/api-keys': 'apiKeys', connect: 'connectors' },
};

export const routes: Routes = [
  ...signInRoutes('Find places to share your work, plan your next step and track what worked.'),
  {
    path: '',
    component: MainLayout,
    canActivateChild: [authGuard],
    children: [
      {
        path: '',
        pathMatch: 'full',
        component: WorkspaceHomePage,
        canActivate: [workspaceHomeGuard],
      },
      { path: 'capture', canActivate: [captureGuard], children: [] },
      settingsPages([
        {
          path: 'settings/api-keys',
          title: 'API keys',
          loadComponent: () => import('./api-keys.page').then((m) => m.XygnalApiKeysPage),
        },
        {
          path: 'connect',
          title: 'Connect an assistant',
          loadComponent: () => import('./connect.page').then((m) => m.ConnectAssistantPage),
        },
      ]),
      {
        path: 'w/:slug',
        canActivate: [workspaceGuard],
        // For every page in it, and also when only the query changes: a product or a record is a query parameter.
        canDeactivate: [unsavedChangesGuard],
        runGuardsAndResolvers: 'always',
        loadComponent: () =>
          import('./features/products/products-shell').then((m) => m.ProductsShell),
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'today' },
          {
            path: 'today',
            title: 'Today',
            loadComponent: () => import('./features/discovery/today.page').then((m) => m.TodayPage),
          },
          {
            path: 'explore',
            title: 'Explore',
            loadComponent: () =>
              import('./features/discovery/explore.page').then((m) => m.ExplorePage),
          },
          {
            path: 'sources',
            title: 'Sources',
            loadComponent: () =>
              import('./features/discovery/sources.page').then((m) => m.SourcesPage),
          },
          workspaceSettingsPages([
            {
              path: 'settings/products',
              title: 'Products',
              loadComponent: () =>
                import('./features/settings/products.page').then((m) => m.ProductsPage),
            },
            {
              path: 'settings/connections',
              title: 'Connections',
              data: { needs: 'Admin' },
              loadComponent: () =>
                import('./features/settings/connections.page').then((m) => m.ConnectionsPage),
            },
            {
              path: 'settings/channel',
              title: 'Channel',
              data: { needs: 'Admin' },
              loadComponent: () =>
                import('./features/settings/channel.page').then((m) => m.ChannelPage),
            },
            {
              path: 'settings/plan',
              title: 'Plan',
              loadComponent: () => import('./features/settings/plan.page').then((m) => m.PlanPage),
            },
            {
              path: 'settings/export',
              title: 'Export',
              data: { needs: 'Admin' },
              loadComponent: () =>
                import('./features/settings/export.page').then((m) => m.ExportPage),
            },
          ]),
          {
            path: 'actions',
            title: 'Actions',
            loadComponent: () =>
              import('./features/actions/actions.page').then((m) => m.ActionsPage),
          },
          {
            path: 'campaigns/report',
            title: 'Report',
            loadComponent: () => import('./features/growth/report').then((m) => m.ReportPage),
          },
          {
            path: 'campaigns',
            title: 'Campaigns',
            loadComponent: () =>
              import('./features/growth/campaigns.page').then((m) => m.CampaignsPage),
          },
          {
            path: 'contacts',
            title: 'Contacts',
            loadComponent: () =>
              import('./features/growth/contacts.page').then((m) => m.ContactsPage),
          },
        ],
      },
      notFoundRoute(),
    ],
  },
];
