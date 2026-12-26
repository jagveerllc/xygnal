import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';
import { PLATFORM_CONFIG } from '@jagveerllc/platform/config';
import { Page } from '@jagveerllc/platform/lists';
import { Evidence, kinds, Source, statuses } from './discovery';

interface Step {
  label: string;
  text: string;
  page: string;
  import?: string;
  tab?: string;
}

/** Why a list in Explore is empty, and what to do about it. */
@Component({
  selector: 'app-no-matches',
  imports: [RouterLink],
  template: `
    @if (why(); as why) {
      <div class="px-5 py-10 max-w-md mx-auto">
        <h2 class="section-title">{{ why.title }}</h2>
        <p class="page-subtitle mb-5">{{ why.text }}</p>
        @if (why.reset) {
          <a
            class="btn btn-secondary"
            [routerLink]="p.link('explore')"
            [queryParams]="{ productId: p.productId(), tab: tab() }"
            >Clear the filters</a
          >
        } @else {
          <ul class="grid gap-4">
            @for (step of steps(); track step.label) {
              <li>
                <a
                  class="link"
                  [routerLink]="p.link(step.page)"
                  [queryParams]="{ productId: p.productId(), import: step.import, tab: step.tab }"
                  >{{ step.label }}</a
                >
                <span class="block text-note">{{ step.text }}</span>
              </li>
            }
          </ul>
        }
      </div>
    } @else {
      <p class="p-5" role="status">Checking your sources…</p>
    }
  `,
})
export class NoMatches {
  readonly tab = input.required<string>();
  readonly q = input('');
  readonly status = input('');
  readonly kind = input('');
  readonly p = inject(Portfolio);
  private readonly research = inject(PLATFORM_CONFIG).customization.features['research'] !== false;
  private readonly found = load(async () => {
    const productId = this.p.productId();
    const [sources, posts] = await Promise.all([
      this.p.all<Source>('/sources'),
      this.p.get<Page<Evidence>>('/signals', { productId, limit: 1 }),
    ]);
    return {
      sources: sources.filter((s) => !productId || s.productId === productId),
      posts: posts.items.length > 0,
    };
  });

  readonly why = computed(() => {
    const product = this.p.product()?.name ?? 'your products';
    if (this.q())
      return { title: `Nothing says “${this.q()}”`, text: 'Try other words.', reset: true };
    const found = this.found.result();
    if (!found && !this.found.error()) return null;
    if (found && !found.sources.length)
      return {
        title: 'Nothing to look through yet',
        text: `Choose where Xygnal looks for people who could use ${product}.`,
      };
    if (found && !found.posts)
      return {
        title: 'Your sources had nothing so far',
        text: 'Feeds and pages are read on a schedule. More sources find more people.',
      };
    const filters = [
      this.kind() && kinds.find((k) => k.id === this.kind())?.label,
      this.tab() === 'opportunities' &&
        !['active', 'new'].includes(this.status()) &&
        statuses.find((s) => s.id === this.status())?.label,
    ].filter((label) => !!label);
    if (filters.length)
      return {
        title: 'Nothing here',
        text: `No match is under “${filters.join('” and “')}”.`,
        reset: true,
      };
    return {
      title: `No new match for ${product}`,
      text: found
        ? 'No post from your sources is waiting for a decision. More sources find more people.'
        : 'More sources find more people.',
    };
  });

  readonly steps = computed<Step[]>(() => {
    const admin = this.p.workspace.canManage();
    if (!this.p.workspace.canEdit()) return [];
    const kinds = this.found.result()?.sources.map((s) => s.kind) ?? [];
    const steps: (Step | false)[] = [
      admin && {
        label: 'Add a feed',
        text: 'Choose a suggested community or a tag, or enter the address of a feed.',
        page: 'sources',
        import: 'feed',
      },
      admin &&
        !kinds.includes('directory') && {
          label: 'Use the starter directory',
          text: 'Communities, events, newsletters, podcasts, places to launch and grants, built in.',
          page: 'sources',
          import: 'directory',
        },
      this.research && {
        label: 'Ask web research',
        text: 'Finds communities and events with Google Search.',
        page: 'explore',
        tab: 'web',
      },
      {
        label: 'Add something you found',
        text: 'A post, an event or a conversation.',
        page: 'sources',
        import: 'manual',
      },
      {
        label: 'Say more about your product',
        text: 'Posts are matched to its audience and the problem it solves.',
        page: 'settings/products',
      },
    ];
    return steps.filter((step) => !!step);
  });
}
