import { Component, computed, effect, ElementRef, inject, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Portfolio } from '@/portfolio';
import { load } from '@/core/load';
import { PLATFORM_CONFIG } from '@jagveerllc/platform/config';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { LoadMore } from '@jagveerllc/platform/lists';
import { PageTitle } from '@jagveerllc/platform/shell';
import { ConfirmService, LoadErrorComponent, ToastService } from '@jagveerllc/platform/ui';
import { Evidence, kindOf, kinds, Opportunity, stage, statuses, summary, View } from './discovery';
import { NoMatches } from './no-matches';
import { Review } from './review';
import { Research } from './research';
import { MatchingNotice } from '../products/matching-notice';
import { SignalArt } from '../products/signal-art';

@Component({
  selector: 'app-explore-page',
  imports: [
    FormsModule,
    LoadErrorComponent,
    LoadMore,
    MatchingNotice,
    NoMatches,
    RegionDatePipe,
    Research,
    Review,
    RouterLink,
    SignalArt,
  ],
  templateUrl: './explore.html',
  styles: `
    .result {
      display: block;
      text-align: left;
      width: 100%;
      position: relative;
      padding: 1rem;
      border-block-end: 1px solid var(--color-line);
    }
    .result:hover {
      background: var(--color-surface-2);
    }
    .result[aria-current='true'] {
      background: var(--color-accent-soft);
      box-shadow: inset 3px 0 var(--accent);
    }
    .result:focus-visible {
      outline-offset: -3px;
    }
    .detail:focus {
      outline: none;
    }
    @media (min-width: 1024px) {
      .results,
      .detail {
        max-height: max(28rem, calc(100dvh - 19rem));
        overflow-y: auto;
        scrollbar-width: thin;
      }
    }
  `,
})
export class ExplorePage {
  readonly summary = summary;
  readonly stage = stage;
  readonly kindOf = kindOf;
  readonly p = inject(Portfolio);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly params = toSignal(this.route.queryParamMap, { requireSync: true });
  readonly tabs = [
    { id: 'opportunities', label: 'Opportunities' },
    { id: 'signals', label: 'Signals' },
    ...(inject(PLATFORM_CONFIG).customization.features['research'] === false
      ? []
      : [{ id: 'web', label: 'Web research' }]),
  ];
  readonly tab = computed(
    () => this.tabs.find((t) => t.id === this.params().get('tab'))?.id ?? 'opportunities'
  );
  readonly id = computed(() => this.params().get('id') ?? '');
  readonly q = computed(() => (this.params().get('q') ?? '').slice(0, 150));
  readonly status = computed(
    () =>
      statuses.find((s) => s.id === this.params().get('status'))?.id ??
      (this.tab() === 'signals' ? '' : 'active')
  );
  readonly kind = computed(() => kinds.find((k) => k.id === this.params().get('kind'))?.id ?? '');
  readonly views = load(() => this.p.all<View>('/views'));
  readonly statuses = statuses;
  readonly kinds = kinds;
  readonly results = this.p.pages<Opportunity | Evidence>(
    () =>
      this.tab() === 'web'
        ? null
        : [
            '/' + this.tab(),
            {
              productId: this.p.productId(),
              status: this.status(),
              kind: this.kind(),
              q: this.q(),
              limit: 20,
            },
          ],
    ['result', 'results']
  );
  readonly saving = signal(false);
  readonly naming = signal(false);
  private readonly panel = viewChild<ElementRef<HTMLElement>>('panel');
  private lastButton?: HTMLButtonElement;
  private lastScroll = 0;
  search = '';
  readonly name = signal('');
  shared = false;
  constructor() {
    const title = inject(PageTitle);
    // An open record names the page after itself.
    effect(() => {
      if (!this.id()) title.set('Explore');
    });
    effect(() => {
      this.search = this.q();
    });
    effect(() => {
      if (this.id()) {
        const el = this.panel()?.nativeElement;
        el?.focus({ preventScroll: true });
        if (el) el.scrollTop = 0;
      }
    });
  }
  opportunityId(item: Opportunity | Evidence) {
    return 'opportunityId' in item ? item.opportunityId : item.id;
  }
  change(params: Record<string, string | null>) {
    return this.router.navigate([], {
      relativeTo: this.route,
      queryParamsHandling: 'merge',
      queryParams: params,
    });
  }
  filter(status = this.status(), kind = this.kind()) {
    const q = this.search.trim() || null;
    void this.change({ status, kind: kind || null, q, id: null });
  }
  select(id: string, button: HTMLButtonElement) {
    this.lastButton = button;
    this.lastScroll = window.scrollY;
    void this.change({ id });
  }
  async close() {
    await this.change({ id: null });
    requestAnimationFrame(() => {
      if (this.lastButton?.isConnected) {
        window.scrollTo(0, this.lastScroll);
        this.lastButton.focus({ preventScroll: true });
      } else document.getElementById('explore-search')?.focus();
    });
  }
  reviewed(id: string) {
    this.toast.success('Decision saved.');
    void this.results.refresh();
    if (this.id() !== id) void this.change({ id });
  }
  apply(v: View) {
    void this.change({
      tab: v.tab,
      q: v.q || null,
      status: v.status ?? '',
      kind: v.kind || null,
      productId: v.productId || null,
      id: null,
    });
  }
  async save() {
    if (!this.name().trim() || this.saving()) return;
    this.saving.set(true);
    try {
      await this.p.post('/views', {
        name: this.name().trim(),
        shared: this.shared,
        tab: this.tab(),
        q: this.q(),
        status: this.status(),
        kind: this.kind(),
        productId: this.p.productId(),
      });
      this.naming.set(false);
      this.name.set('');
      this.shared = false;
      this.views.refresh();
      this.toast.success('View saved.');
    } catch {
      /* Preserve the name for a retry. */
    } finally {
      this.saving.set(false);
    }
  }
  async remove(view: View) {
    if (
      !(await this.confirm.ask({
        title: 'Delete view?',
        message: view.shared
          ? 'This removes the saved filters for everyone in this workspace.'
          : 'Your saved filters will be removed.',
        confirmLabel: 'Delete',
      }))
    )
      return;
    try {
      await this.p.delete('/views/' + view.id);
      this.views.refresh();
    } catch {
      /* Error shown by interceptor. */
    }
  }
}
