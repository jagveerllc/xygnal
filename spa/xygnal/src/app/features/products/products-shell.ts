import { Component, inject, OnInit } from '@angular/core';
import { Portfolio } from '@/portfolio';
import { RouterLink, RouterOutlet } from '@angular/router';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { WorkspaceShell, Workspaces } from '@jagveerllc/platform/shell';

/** Every `/w/:slug` page, with the workspace's products and their filter above it. */
@Component({
  selector: 'app-products-shell',
  imports: [RouterOutlet, RouterLink, LoadErrorComponent, WorkspaceShell],
  providers: [Portfolio],
  template: `
    @if (!workspaces.included()) {
      <!-- It says so, and how to add the app to the plan. -->
      <app-workspace-shell />
    } @else if (p.pending()) {
      <div class="page" role="status">Loading products…</div>
    } @else if (p.failed()) {
      <div class="page">
        <app-load-error message="Couldn’t load your products." (retry)="p.reload()" />
      </div>
    } @else {
      @if (p.products().length) {
        <div class="portfolio-bar">
          <div class="mx-auto flex w-full max-w-6xl gap-2 px-4 sm:px-6 lg:px-8 items-center">
            <svg
              viewBox="0 0 24 24"
              class="size-4 shrink-0 text-accent-fg"
              stroke="currentColor"
              fill="none"
              stroke-width="1.6"
              aria-hidden="true"
            >
              <path
                d="m2 8 10-5 10 5-10 5ZM2 12l10 5 10-5M2 16l10 5 10-5"
                stroke-linejoin="round"
              />
            </svg>
            <select
              class="select max-w-44 min-w-0 text-sm"
              aria-label="Filter by product"
              #filter
              (change)="choose(filter)"
            >
              <option value="" [selected]="!p.productId()">All products</option>
              @for (item of p.products(); track item.id) {
                <option [value]="item.id" [selected]="p.productId() === item.id">
                  {{ item.name }}{{ item.isSample ? ' (sample)' : '' }}
                </option>
              }
            </select>
            <a
              class="ml-auto inline-flex shrink-0 gap-1.5 items-center text-xs text-fg-2 hover:text-fg py-3"
              [routerLink]="p.link('sources')"
              [queryParams]="{ productId: p.productId() }"
            >
              <svg
                viewBox="0 0 24 24"
                stroke="currentColor"
                class="size-4"
                stroke-width="1.65"
                fill="none"
                aria-hidden="true"
              >
                <ellipse cx="12" cy="5" rx="8" ry="3" />
                <path d="M4 5v14a8 3 0 0 0 16 0V5M4 12a8 3 0 0 0 16 0" />
              </svg>
              Sources
            </a>
            @if (workspaces.canEdit()) {
              <a
                class="btn btn-icon btn-ghost btn-sm"
                [routerLink]="p.link('sources')"
                [queryParams]="{ productId: p.productId(), import: 'manual' }"
                aria-label="Add a signal"
                title="Add a signal"
              >
                <svg
                  class="size-4"
                  stroke="currentColor"
                  stroke-width="2"
                  viewBox="0 0 24 24"
                  fill="none"
                  aria-hidden="true"
                >
                  <path d="M4 12h16M12 4v16" />
                </svg>
              </a>
            }
          </div>
        </div>
      }
      <router-outlet />
    }
  `,
})
export class ProductsShell implements OnInit {
  readonly p = inject(Portfolio);
  readonly workspaces = inject(Workspaces);

  ngOnInit() {
    if (this.workspaces.included()) void this.p.reload();
  }

  /** Shows the product that is really selected: someone with unsaved work may stay. */
  async choose(filter: HTMLSelectElement) {
    await this.p.select(filter.value);
    filter.value = this.p.productId() ?? '';
  }
}
