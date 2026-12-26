import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { LoadMore } from '@jagveerllc/platform/lists';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { Portfolio } from '@/portfolio';
import { Action, isOpen, labels, names } from './types';

/** The actions of a product, of one match or of one campaign, by whether something is still to do. */
@Component({
  selector: 'app-action-list',
  imports: [FormsModule, LoadErrorComponent, LoadMore, RegionDatePipe, RouterLink],
  template: `
    <div class="flex flex-wrap justify-between items-center gap-3 mb-4">
      <div class="tabs flex-1" role="group" aria-label="Show actions">
        @for (f of filters; track f) {
          <button
            type="button"
            class="tab capitalize"
            [class.tab-active]="filter() === f"
            [attr.aria-pressed]="filter() === f"
            (click)="filter.set(f)"
          >
            {{ f }}
          </button>
        }
      </div>
      <label class="flex gap-2 items-center text-sm"
        ><input class="checkbox" type="checkbox" [(ngModel)]="mine" />Assigned to me</label
      >
    </div>
    @if (actions.error()) {
      <app-load-error
        message="Couldn’t load your actions."
        [busy]="actions.loading()"
        (retry)="actions.refresh()"
      />
    } @else if (actions.items().length) {
      <ul #rows class="card-flush">
        @for (a of actions.items(); track a.id) {
          <li class="border-t border-line first:border-t-0">
            <button
              type="button"
              class="list-row flex-wrap w-full text-left hover:bg-surface-2 focus-visible:bg-surface-2 gap-2"
              (click)="opened.emit(a.id)"
            >
              <span class="block grow min-w-0 max-w-full">
                <span class="block section-kicker"
                  >{{ p.name(a.productId) }} · {{ names[a.channel] }}</span
                >
                <span class="block card-title my-1">{{ a.title }}</span>
                <span class="block text-note">
                  {{ p.team.owner(a.ownerId) }}
                  @if (a.dueAt) {
                    · Due {{ a.dueAt | regionDate }}
                  }
                </span>
              </span>
              <span
                class="badge"
                [class.badge-accent]="isOpen(a)"
                [class.badge-warning]="!!a.problem"
                >{{ labels[a.status] }}</span
              >
            </button>
          </li>
        }
      </ul>
      <app-load-more [list]="actions" [within]="rows" />
    } @else if (actions.loading()) {
      <p class="text-note" role="status">Loading actions…</p>
    } @else {
      <section class="panel empty-state">
        <h2 class="empty-title">{{ none() }}</h2>
        <p class="empty-text">
          Start from an opportunity or create a task for someone on your team.
        </p>
        <a
          class="btn btn-secondary mt-4"
          [routerLink]="p.link(p.products().length ? 'explore' : 'settings/products')"
          [queryParams]="{ productId: p.productId() }"
          >{{ p.products().length ? 'Explore opportunities' : 'Set up a product' }}</a
        >
      </section>
    }
  `,
})
export class ActionList {
  readonly p = inject(Portfolio);
  readonly opportunityId = input<string | null>(null);
  readonly campaignId = input<string | null>(null);
  readonly opened = output<string>();
  readonly names = names;
  readonly labels = labels;
  readonly isOpen = isOpen;
  readonly filters = ['open', 'closed', 'all'] as const;
  readonly filter = signal<(typeof this.filters)[number]>('open');
  readonly mine = signal(false);
  readonly actions = this.p.pages<Action>(
    () => [
      '/actions',
      {
        productId: this.p.productId(),
        opportunityId: this.opportunityId(),
        campaignId: this.campaignId(),
        status: this.filter() === 'all' ? null : this.filter(),
        mine: this.mine() || null,
      },
    ],
    ['action', 'actions']
  );
  readonly none = computed(() => {
    const kind = this.filter() === 'all' ? 'actions' : this.filter() + ' actions';
    return `No ${kind} ${this.mine() ? 'assigned to you' : 'here'}`;
  });
}
