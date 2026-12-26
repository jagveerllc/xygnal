import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { formatNumber, RegionDatePipe, RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { errorMessage } from '@jagveerllc/platform/http';
import { attachmentName, LoadErrorComponent, saveBlob } from '@jagveerllc/platform/ui';
import { firstValueFrom } from 'rxjs';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';
import { kinds } from '../discovery/discovery';
import { CampaignTabs } from './campaign-tabs';
import { effortText, outcomeText, timeText } from './types';

interface Row {
  /** Missing when the person can't open it. */
  actionId?: string;
  productId: string;
  product: string;
  kind?: string;
  title: string;
  url?: string;
  /** Missing when only its results fall into the period. */
  doneAt?: string;
  minutes: number;
  spendCents: number;
  salesCents: number;
  results: { kind: string; count: number }[];
}
interface Verified {
  productId: string;
  visits: number;
  signups: number;
  activations: number;
  salesCents: number;
}
export interface Report {
  from: string;
  to: string;
  rows: Row[];
  verified: Verified[];
}

const periods = [
  { id: 'month', label: 'This month' },
  { id: 'last', label: 'Last month' },
  { id: '90', label: 'Last 90 days' },
  { id: '365', label: 'Last 12 months' },
];

/** The period in the person's own time zone. */
export function range(id: string, now = new Date()) {
  const month = (offset: number) =>
    new Date(now.getFullYear(), now.getMonth() + offset, 1).toISOString();
  if (id === 'month') return { from: month(0) };
  if (id === 'last') return { from: month(-1), to: month(0) };
  return { from: new Date(now.getTime() - Number(id) * 86_400_000).toISOString() };
}

const good = ['reply', 'accepted', 'signup', 'activation', 'sale'];

function sum(rows: Row[]) {
  const counts = new Map<string, number>();
  for (const { kind, count } of rows.flatMap((row) => row.results)) {
    counts.set(kind, (counts.get(kind) ?? 0) + count);
  }
  const total = (key: 'minutes' | 'spendCents' | 'salesCents') =>
    rows.reduce((all, row) => all + row[key], 0);
  return {
    done: rows.filter((row) => row.doneAt).length,
    minutes: total('minutes'),
    spend: total('spendCents'),
    sales: total('salesCents'),
    results: [...counts].map(([kind, count]) => outcomeText({ kind, count })).join(', '),
    good: good.reduce((all, kind) => all + (counts.get(kind) ?? 0), 0),
  };
}

/** Which kind of place brought the most for the time. Nothing when there is no other to compare it with. */
export function best(places: { label: string; minutes: number; good: number }[]) {
  const timed = places.filter((place) => place.minutes > 0);
  const [first] = [...timed].sort((a, b) => b.good / b.minutes - a.good / a.minutes);
  return timed.length > 1 && first.good > 0 ? first : undefined;
}

/** What was done in a period and what came of it: to see what works, and to pass on. */
@Component({
  selector: 'app-report',
  imports: [
    CampaignTabs,
    FormsModule,
    LoadErrorComponent,
    RegionDatePipe,
    RegionNumberPipe,
    RouterLink,
  ],
  template: ` <div class="page">
    <div class="print:hidden">
      <header class="page-header">
        <div>
          <h1 class="page-title">Report</h1>
          <p class="page-subtitle">What was done, what came of it and what is worth repeating.</p>
        </div>
      </header>
      <app-campaign-tabs current="Report" />
    </div>
    <div class="mb-5 flex flex-wrap items-center justify-between gap-3 print:hidden">
      <select class="select w-full sm:w-56" aria-label="Reporting period" [(ngModel)]="period">
        @for (item of periods; track item.id) {
          <option [value]="item.id">{{ item.label }}</option>
        }
      </select>
      @if (report.result()?.rows?.length) {
        <div class="page-actions">
          <button type="button" class="btn btn-secondary" (click)="print()">
            Print or save as PDF
          </button>
          <button type="button" class="btn btn-secondary" [disabled]="saving()" (click)="csv()">
            Download CSV
          </button>
        </div>
      }
    </div>
    @if (report.error()) {
      <app-load-error
        [message]="errorMessage(report.error())"
        [busy]="report.busy()"
        (retry)="report.refresh()"
      />
    } @else if (report.result(); as r) {
      <div class="mb-5">
        <h2 class="subhead">{{ p.product()?.name ?? p.workspace.current()?.name }}</h2>
        <p class="text-note">
          {{ r.from | regionDate }} – {{ lastDay() | regionDate }}
          @if (p.product()?.isSample) {
            · Sample activity
          }
        </p>
      </div>
      @if (r.rows.length || r.verified.length) {
        <div class="grid grid-cols-[minmax(0,1fr)] gap-5">
          <section class="card" aria-label="Totals">
            <dl class="grid grid-cols-2 gap-4 sm:grid-cols-4">
              <div>
                <dt class="stat-label">Actions done</dt>
                <dd class="stat-value">{{ totals().done | regionNumber }}</dd>
              </div>
              <div>
                <dt class="stat-label">Time</dt>
                <dd class="stat-value">{{ time(totals().minutes) || '–' }}</dd>
              </div>
              <div>
                <dt class="stat-label">Spent</dt>
                <dd class="stat-value">{{ usd(totals().spend) }}</dd>
              </div>
              <div>
                <dt class="stat-label">Recorded net sales</dt>
                <dd class="stat-value">{{ usd(totals().sales) }}</dd>
              </div>
            </dl>
            <p class="mt-4">{{ totals().results || 'No results recorded yet.' }}</p>
          </section>
          @if (products().length > 1 || r.verified.length) {
            <section class="card">
              <h3 class="section-title mb-3">By product</h3>
              <div class="table-wrap" tabindex="0" role="region" aria-label="By product">
                <table class="data-table">
                  <thead>
                    <tr>
                      <th scope="col">Product</th>
                      <th scope="col">Done</th>
                      <th scope="col">Time</th>
                      <th scope="col">Recorded by hand</th>
                      <th scope="col">Reported by the product</th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (row of products(); track row.id) {
                      <tr>
                        <td class="font-medium">{{ row.name }}</td>
                        <td>{{ row.done | regionNumber }}</td>
                        <td class="whitespace-nowrap">{{ time(row.minutes) || '–' }}</td>
                        <td>{{ row.results || '–' }}</td>
                        <td>{{ row.verified || '–' }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            </section>
          }
          @if (places().length) {
            <section class="card">
              <h3 class="section-title">What worked</h3>
              @if (best(); as place) {
                <p class="mt-1">
                  {{ place.label }} brought the most for the time: {{ place.good | regionNumber }}
                  {{ place.good === 1 ? 'good result' : 'good results' }} in
                  {{ time(place.minutes) }}.
                </p>
              }
              <div class="table-wrap mt-3" tabindex="0" role="region" aria-label="What worked">
                <table class="data-table">
                  <thead>
                    <tr>
                      <th scope="col">Where</th>
                      <th scope="col">Done</th>
                      <th scope="col">Time</th>
                      <th scope="col">Results</th>
                      <th scope="col">Good results per hour</th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (row of places(); track row.label) {
                      <tr>
                        <td class="font-medium">{{ row.label }}</td>
                        <td>{{ row.done | regionNumber }}</td>
                        <td class="whitespace-nowrap">{{ time(row.minutes) || '–' }}</td>
                        <td>{{ row.results || '–' }}</td>
                        <td>
                          {{
                            row.minutes
                              ? ((60 * row.good) / row.minutes | regionNumber: oneDigit)
                              : '–'
                          }}
                        </td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
              <p class="text-note mt-3">
                Good results are replies, acceptances, signups, activations and sales. A few of them
                don’t prove much yet.
              </p>
            </section>
          }
          @if (r.rows.length) {
            <section class="card">
              <h3 class="section-title mb-2">What was done</h3>
              <ul>
                @for (row of r.rows; track $index) {
                  <li class="border-t border-line py-3 break-inside-avoid">
                    <p class="text-note">
                      {{ row.doneAt ? (row.doneAt | regionDate) : 'Done earlier' }} ·
                      {{ row.product }} · {{ place(row.kind) }}
                    </p>
                    <p class="font-medium">
                      @if (row.actionId) {
                        <a
                          class="hover:text-accent-fg"
                          [routerLink]="p.link('actions')"
                          [queryParams]="{ productId: row.productId, actionId: row.actionId }"
                          >{{ row.title }}</a
                        >
                      } @else {
                        {{ row.title }}
                      }
                    </p>
                    @if (row.url) {
                      <a
                        class="link text-sm break-all"
                        target="_blank"
                        rel="noopener noreferrer"
                        [href]="row.url"
                        >{{ row.url }}</a
                      >
                    }
                    @if (line(row); as text) {
                      <p class="text-fg-2">{{ text }}</p>
                    }
                  </li>
                }
              </ul>
            </section>
          }
        </div>
      } @else {
        <div class="empty-state panel">
          <h2 class="empty-title">Nothing in this period</h2>
          <p class="empty-text">
            Actions appear here once they are done, with the results that you record for them.
          </p>
          <a
            class="btn btn-secondary mt-4"
            [routerLink]="p.link('actions')"
            [queryParams]="{ productId: p.productId() }"
            >View actions</a
          >
        </div>
      }
    } @else {
      <p role="status">Loading the report…</p>
    }
  </div>`,
})
export class ReportPage {
  readonly p = inject(Portfolio);
  private readonly http = inject(HttpClient);
  readonly periods = periods;
  readonly period = signal('month');
  readonly errorMessage = errorMessage;
  readonly time = timeText;
  readonly oneDigit: Intl.NumberFormatOptions = { maximumFractionDigits: 1 };
  readonly saving = signal(false);

  private readonly query = computed(() => ({
    productId: this.p.productId(),
    ...range(this.period()),
  }));
  readonly report = load(() => this.p.get<Report>('/report', this.query()));
  private readonly rows = computed(() => this.report.result()?.rows ?? []);
  /** The end itself is not part of the period. */
  readonly lastDay = computed(() => {
    const end = this.report.result()?.to;
    return end && new Date(Date.parse(end) - 1).toISOString();
  });
  readonly totals = computed(() => sum(this.rows()));
  readonly products = computed(() => {
    const verified = this.report.result()?.verified ?? [];
    const ids = new Set([...this.rows(), ...verified].map((row) => row.productId));
    return [...ids]
      .map((id) => ({
        id,
        name: this.p.name(id),
        ...sum(this.rows().filter((row) => row.productId === id)),
        verified: this.reported(verified.find((v) => v.productId === id)),
      }))
      .sort((a, b) => a.name.localeCompare(b.name));
  });
  readonly places = computed(() => {
    const labels = new Set(this.rows().map((row) => this.place(row.kind)));
    return [...labels]
      .map((label) => ({ label, ...sum(this.rows().filter((r) => this.place(r.kind) === label)) }))
      .sort((a, b) => b.good - a.good || b.done - a.done);
  });
  readonly best = computed(() => best(this.places()));

  place(kind?: string) {
    return (kind && kinds.find((k) => k.id === kind)?.label) || 'Other work';
  }

  usd(cents: number) {
    return formatNumber(cents / 100, { style: 'currency', currency: 'USD' });
  }

  line(row: Row) {
    const results = row.results.map(outcomeText).join(', ');
    return [results, effortText(row.minutes, row.spendCents, row.salesCents)]
      .filter(Boolean)
      .join(' · ');
  }

  private reported(v?: Verified) {
    if (!v) return '';
    const counts = [
      { kind: 'visit', count: v.visits },
      { kind: 'signup', count: v.signups },
      { kind: 'activation', count: v.activations },
    ];
    return [
      ...counts.filter((c) => c.count).map(outcomeText),
      ...(v.salesCents ? [this.usd(v.salesCents) + ' net sales'] : []),
    ].join(', ');
  }

  print() {
    window.print();
  }

  async csv() {
    this.saving.set(true);
    try {
      const { from, to } = this.report.result()!;
      const productId = this.p.productId();
      const response = await firstValueFrom(
        this.http.get(this.p.base() + '/report/csv', {
          params: { from, to, ...(productId ? { productId } : {}) },
          responseType: 'blob',
          observe: 'response',
        })
      );
      saveBlob(response.body!, attachmentName(response, 'report.csv'));
    } catch {
      /* The toast says why. */
    } finally {
      this.saving.set(false);
    }
  }
}
