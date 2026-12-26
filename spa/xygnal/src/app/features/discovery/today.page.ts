import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Portfolio } from '@/portfolio';
import { Welcome } from '../products/welcome';
import { SignalArt } from '../products/signal-art';
import { load } from '@/core/load';
import { RegionDatePipe, RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';
import { Page } from '@jagveerllc/platform/lists';
import { labels } from '../actions/types';
import { Opportunity, Source, summary, Task } from './discovery';

interface FollowUp {
  id: string;
  name: string;
  followUpAt?: string;
  productId: string;
}
interface Day {
  first?: Opportunity;
  lists: { title: string; status: string; items: Opportunity[] }[];
  sources: Source[];
  actions: readonly Task[];
  follow: FollowUp[];
  work: Workload[];
}
/** What waits for somebody at one product. */
interface Workload {
  productId: string;
  new: number;
  due: number;
  waiting: number;
  open: number;
}
@Component({
  selector: 'app-today-page',
  imports: [LoadErrorComponent, RegionDatePipe, RegionNumberPipe, RouterLink, SignalArt, Welcome],
  template: ` <div class="page">
    @if (!p.products().length) {
      <app-welcome />
    } @else {
      <div class="page-header">
        <div>
          <h1 class="page-title">Today</h1>
          <p class="page-subtitle">{{ now | regionDate: today }}</p>
        </div>
        <div class="page-actions">
          <a class="btn btn-secondary" [routerLink]="p.link('explore')" [queryParams]="params()"
            >Explore all <span aria-hidden="true">→</span></a
          >
        </div>
      </div>
      @if (day.error()) {
        <app-load-error
          message="Couldn’t load today’s work."
          [busy]="day.busy()"
          (retry)="day.refresh()"
        />
      } @else if (day.result(); as d) {
        <div class="grid gap-x-8 gap-y-6 lg:grid-cols-[minmax(0,1fr)_19rem]">
          <div class="min-w-0">
            @if (d.first; as first) {
              <section class="panel spotlight">
                <app-signal-art class="absolute right-0 bottom-0 opacity-25 lg:opacity-50 w-80" />
                <div class="relative">
                  <div class="mb-5 flex flex-wrap items-center gap-2">
                    <span class="section-kicker">Up next</span><span class="text-note">/</span
                    ><span>{{ p.name(first.productId) }}</span>
                  </div>
                  <h2
                    class="mb-3 max-w-lg font-display text-xl sm:text-[1.7rem] tracking-tight font-semibold leading-tight"
                  >
                    {{ first.title }}
                  </h2>
                  <p class="text-fg-2 mb-3 line-clamp-3 max-w-xl">{{ summary(first) }}</p>
                  @if (summary(first) !== first.nextStep) {
                    <p class="text-fg-2 max-w-lg">{{ first.nextStep }}</p>
                  }
                  <div class="mt-6 flex flex-wrap gap-3 items-center">
                    <a
                      class="btn btn-primary"
                      [routerLink]="p.link('explore')"
                      [queryParams]="{ productId: p.productId(), id: first.id }"
                      >Review opportunity <span aria-hidden="true">→</span></a
                    >
                    @if (first.conflict) {
                      <span class="badge badge-warning">Conflicting dates</span>
                    } @else if (first.deadline) {
                      <span>Due {{ first.deadline | regionDate }}</span>
                    }
                  </div>
                </div>
              </section>
              @for (list of d.lists; track list.status) {
                <div class="section-header mt-7 mb-2">
                  <h2 class="section-title">{{ list.title }}</h2>
                  <a
                    class="link text-sm"
                    [routerLink]="p.link('explore')"
                    [queryParams]="{ productId: p.productId(), status: list.status }"
                    >See all<span class="sr-only">: {{ list.title }}</span></a
                  >
                </div>
                @for (item of list.items; track item.id) {
                  <a
                    [routerLink]="p.link('explore')"
                    [queryParams]="{ productId: p.productId(), id: item.id }"
                    class="flex items-center gap-3 py-4 border-b border-line group"
                  >
                    <span class="block min-w-0 flex-1"
                      ><span class="text-note block"
                        >{{ p.name(item.productId) }} · {{ item.signalCount }}
                        {{ item.signalCount === 1 ? 'signal' : 'signals' }}
                        @if (item.conflict) {
                          · Check dates
                        } @else if (item.deadline) {
                          · {{ item.progress === 'missed' ? 'Missed, was due' : 'Due' }}
                          {{ item.deadline | regionDate }}
                        }
                      </span>
                      <strong class="font-medium block text-base group-hover:text-accent-fg">{{
                        item.title
                      }}</strong>
                      <span class="text-note line-clamp-2">{{ summary(item) }}</span></span
                    >
                    <span class="text-fg-3 group-hover:text-accent-fg" aria-hidden="true">→</span>
                  </a>
                }
              }
            } @else {
              <div class="card">
                <h2 class="subhead">
                  {{ d.sources.length ? 'No new matches' : 'Choose a first source' }}
                </h2>
                <p class="page-subtitle mb-5">
                  {{
                    d.sources.length
                      ? 'Check the source status or explore past decisions.'
                      : 'Use the built-in directory, add a feed or record an observation.'
                  }}
                </p>
                <a [routerLink]="p.link('sources')" [queryParams]="params()" class="btn btn-primary"
                  >View sources</a
                >
              </div>
            }
            @if (d.work.length) {
              <section class="mt-8">
                <h2 class="section-title mb-2">By product</h2>
                <div class="table-wrap" tabindex="0" role="region" aria-label="By product">
                  <table class="data-table">
                    <thead>
                      <tr>
                        <th scope="col">Product</th>
                        @for (column of columns; track column.key) {
                          <th scope="col">{{ column.label }}</th>
                        }
                      </tr>
                    </thead>
                    <tbody>
                      @for (row of d.work; track row.productId) {
                        <tr>
                          <td class="font-medium">
                            <a
                              class="link"
                              [routerLink]="p.link('today')"
                              [queryParams]="{ productId: row.productId }"
                              >{{ p.name(row.productId) }}</a
                            >
                          </td>
                          @for (column of columns; track column.key) {
                            <td>
                              @if (row[column.key]; as count) {
                                <a
                                  class="link"
                                  [routerLink]="p.link(column.page)"
                                  [queryParams]="{
                                    productId: row.productId,
                                    status: column.status,
                                  }"
                                  >{{ count | regionNumber
                                  }}<span class="sr-only">
                                    {{ column.label }}, {{ p.name(row.productId) }}</span
                                  ></a
                                >
                              } @else {
                                0
                              }
                            </td>
                          }
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              </section>
            }
          </div>
          <aside class="min-w-0 space-y-7">
            <section>
              <div class="section-header">
                <h2 class="section-title">To do</h2>
                <a class="link text-sm" [routerLink]="p.link('actions')" [queryParams]="params()"
                  >All actions</a
                >
              </div>
              @for (a of d.actions; track a.id) {
                <a
                  [routerLink]="p.link('actions')"
                  [queryParams]="{ productId: a.productId, actionId: a.id }"
                  class="block border-t border-line py-3 hover:text-accent-fg"
                >
                  <p class="text-note">
                    {{ p.name(a.productId) }} · {{ labels[a.status] }}
                    @if (!a.ownerId) {
                      · {{ p.team.owner() }}
                    }
                  </p>
                  <span>{{ a.title }}</span>
                  @if (a.dueAt) {
                    <p class="text-note" [class.text-warning-fg]="a.dueAt < now">
                      Due {{ a.dueAt | regionDate: 'dateTime' }}
                    </p>
                  }
                </a>
              } @empty {
                <p class="text-note">
                  Nothing to do. Actions that are yours or nobody’s show here.
                </p>
              }
            </section>
            @if (d.follow.length) {
              <section>
                <h2 class="section-title mb-2">Follow-ups due</h2>
                @for (c of d.follow; track c.id) {
                  <a
                    class="block border-t border-line py-3 hover:text-accent-fg"
                    [routerLink]="p.link('contacts')"
                    [queryParams]="{ productId: c.productId, contactId: c.id }"
                  >
                    {{ c.name
                    }}<span class="text-note block"
                      >{{ p.name(c.productId) }} · {{ c.followUpAt | regionDate }}</span
                    >
                  </a>
                }
              </section>
            }
            <section>
              <div class="section-header">
                <h2 class="section-title">Source health</h2>
                <a class="link text-sm" [routerLink]="p.link('sources')" [queryParams]="params()"
                  >Manage</a
                >
              </div>
              @for (source of d.sources.slice(0, 5); track source.id) {
                <div class="border-t border-line py-3">
                  <div class="flex items-center justify-between gap-3">
                    <span class="truncate">{{ source.name }}</span><span
                      class="badge capitalize"
                      [class.badge-success]="source.status === 'ready'"
                      [class.badge-warning]="source.status !== 'ready'"
                      >{{ source.status }}</span
                    >
                  </div>
                  <p class="text-note">
                    {{ p.name(source.productId) }} ·
                    {{
                      source.lastSuccessAt
                        ? (source.lastSuccessAt | regionDate: 'dateTime')
                        : 'No successful sync yet'
                    }}
                  </p>
                </div>
              } @empty {
                <p class="text-note">No sources connected.</p>
              }
            </section>
          </aside>
        </div>
      } @else {
        <p role="status">Checking for opportunities…</p>
      }
    }
  </div>`,
  styles: `
    .spotlight {
      position: relative;
      isolation: isolate;
      overflow: hidden;
      padding: clamp(1.3rem, 3vw, 2.3rem);
      /* Theme tokens only: a fixed dark gradient made the text unreadable in the light theme. */
      background: linear-gradient(
        140deg,
        color-mix(in srgb, var(--accent) 9%, var(--color-surface)),
        var(--color-surface) 70%
      );
      border-color: var(--color-accent-line);
    }
  `,
})
export class TodayPage {
  readonly summary = summary;
  readonly labels = labels;
  readonly p = inject(Portfolio);
  readonly now = new Date().toISOString();
  readonly today = { weekday: 'long', month: 'long', day: 'numeric' } as const;
  readonly columns = [
    { key: 'new', label: 'New matches', page: 'explore', status: 'new' },
    { key: 'due', label: 'Due soon', page: 'explore', status: 'due' },
    { key: 'waiting', label: 'No action yet', page: 'explore', status: 'waiting' },
    { key: 'open', label: 'Open actions', page: 'actions', status: undefined },
  ] as const;
  readonly params = computed(() => ({ productId: this.p.productId() }));
  readonly day = load<Day>(async () => {
    const productId = this.p.productId();
    if (!this.p.products().length)
      return { lists: [], sources: [], actions: [], follow: [], work: [] };
    const five = async <T>(path: string, status?: string) =>
      (await this.p.get<Page<T>>(path, { productId, status, limit: 5 })).items;
    const [fresh, due, waiting, allSources, actions, contacts, workload] = await Promise.all([
      five<Opportunity>('/opportunities', 'new'),
      five<Opportunity>('/opportunities', 'due'),
      five<Opportunity>('/opportunities', 'waiting'),
      this.p.all<Source>('/sources'),
      // What is due first, of theirs and of what nobody has.
      five<Task>('/actions', 'todo'),
      // The earliest follow-up first.
      this.p.workspace.canManage() ? five<FollowUp>('/contacts') : [],
      !productId && this.p.products().length > 1 ? this.p.get<Workload[]>('/workload') : [],
    ]);
    // Each one shows once, in the first list that has it.
    const first = fresh[0] ?? due[0] ?? waiting[0];
    const shown = new Set([first?.id]);
    const lists = [
      { title: 'Due soon', status: 'due', items: due },
      { title: 'Qualified, no action yet', status: 'waiting', items: waiting },
      { title: 'Also worth a look', status: 'new', items: fresh },
    ].map((l) => ({ ...l, items: l.items.filter(({ id }) => !shown.has(id) && shown.add(id)) }));
    return {
      first,
      work: this.p.products().flatMap((p) => workload.filter((w) => w.productId === p.id)),
      lists: lists.filter((l) => l.items.length),
      sources: allSources
        .filter((v) => !productId || v.productId === productId)
        .sort((a, b) => Number(a.status === 'ready') - Number(b.status === 'ready')),
      actions,
      follow: contacts.filter((c) => c.followUpAt && c.followUpAt <= this.now),
    };
  });
}
