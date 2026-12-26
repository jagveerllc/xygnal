import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { CommandPalette, PaletteButton } from '@jagveerllc/platform/palette';
import { AppShell, NavItem, Workspaces } from '@jagveerllc/platform/shell';
import { Search } from '@/core/search';

/** The frame around every page. The product someone filters by stays when they open another page. */
@Component({
  selector: 'app-main-layout',
  imports: [AppShell, CommandPalette, PaletteButton],
  template: `
    <app-shell [nav]="nav()"><app-palette-button appbarTools /></app-shell>
    <app-command-palette [nav]="nav()" [source]="search" />
  `,
})
export class MainLayout {
  protected readonly search = inject(Search);
  private readonly workspaces = inject(Workspaces);
  private readonly params = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });

  protected readonly nav = computed<NavItem[]>(() => {
    const workspace = this.workspaces.current();
    if (!workspace) return [];
    const queryParams = { productId: this.params().get('productId') };
    const page = (label: string): NavItem => ({
      label,
      link: ['/w', workspace.slug, label.toLowerCase()],
      queryParams,
    });
    return [
      page('Today'),
      page('Explore'),
      page('Actions'),
      page('Campaigns'),
      ...(this.workspaces.canManage() ? [page('Contacts')] : []),
    ];
  });
}
