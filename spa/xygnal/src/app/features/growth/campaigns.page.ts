import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { RegionDatePipe, RegionNumberPipe } from '@jagveerllc/platform/i18n';
import { ConfirmService, LoadErrorComponent, ToastService } from '@jagveerllc/platform/ui';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';
import { CampaignForm } from './campaign-form';
import { CampaignLinks } from './campaign-links';
import { CampaignTabs } from './campaign-tabs';
import { EventKey } from './event-key';
import { Results } from './results';
import { Action, isOpen, labels } from '../actions/types';
import { LaunchPlan } from './launch-plan';
import { Campaign, effortText, outcomeKinds, outcomeText } from './types';

interface Row {
  productId: string;
  campaignId?: string;
  actionId?: string;
  channel: string;
  minutes: number;
  spendCents: number;
  visits: number;
  verifiedSignups: number;
  verifiedActivations: number;
  verifiedRevenueCents: number;
  firstTouchActivations: number;
  manualRevenueCents: number;
  manual: { kind: string; count: number }[];
}
interface Report {
  sample: boolean;
  from: string;
  to: string;
  rows: Row[];
}

/** Campaigns and what they brought. `?campaignId=` opens one. */
@Component({
  selector: 'app-campaigns',
  imports: [
    CampaignForm,
    CampaignLinks,
    CampaignTabs,
    EventKey,
    FormsModule,
    LaunchPlan,
    LoadErrorComponent,
    Results,
    RegionDatePipe,
    RegionNumberPipe,
    RouterLink,
  ],
  templateUrl: './campaigns.page.html',
})
export class CampaignsPage {
  readonly p = inject(Portfolio);
  private readonly router = inject(Router);
  private readonly confirm = inject(ConfirmService);
  private readonly toast = inject(ToastService);
  private readonly query = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  readonly canEdit = this.p.workspace.canEdit;
  readonly admin = this.p.workspace.canManage;
  readonly text = outcomeText;
  readonly effort = effortText;
  readonly kinds = outcomeKinds;
  readonly usd: Intl.NumberFormatOptions = { style: 'currency', currency: 'USD' };

  readonly campaigns = load(() =>
    this.p.all<Campaign>('/campaigns', { productId: this.p.productId() })
  );
  private readonly wanted = computed(() => this.query().get('campaignId'));
  /** Of the open campaign, or of all of them. */
  readonly actions = load(() =>
    this.p.all<Action>('/actions', {
      productId: this.p.productId(),
      campaignId: this.wanted(),
    })
  );
  readonly current = computed(() => this.campaigns.result()?.find((c) => c.id === this.wanted()));
  /** The address names a campaign that isn't there: it was deleted, or it is another product's. */
  readonly missing = computed(
    () => !!this.wanted() && !!this.campaigns.result() && !this.campaigns.busy() && !this.current()
  );
  readonly campaignId = computed(() => this.current()?.id);
  readonly product = computed(
    () => this.p.products().find((p) => p.id === this.current()?.productId) ?? this.p.product()
  );
  readonly campaignActions = computed(() =>
    (this.actions.result() ?? []).filter((a) => a.status !== 'canceled')
  );
  /** What the open campaign is made of, in the order it is due. */
  readonly plan = computed(() =>
    this.current()
      ? [...this.campaignActions()].sort((a, b) => (a.dueAt ?? 'z').localeCompare(b.dueAt ?? 'z'))
      : []
  );
  readonly isOpen = isOpen;
  readonly labels = labels;
  readonly days = signal(30);
  readonly period = computed(() => ({
    productId: this.product()?.id,
    campaignId: this.campaignId(),
    from: new Date(Date.now() - this.days() * 86400000).toISOString(),
  }));
  readonly report = load(async () => {
    // Which product a linked campaign belongs to is known once the campaigns are there.
    const ready = !this.wanted() || this.current();
    const period = this.period();
    return ready ? this.p.get<Report>('/analytics', period) : undefined;
  });
  readonly failed = computed(() => this.campaigns.error() || this.report.error());

  readonly editing = signal<'campaign' | 'new' | 'launch' | null>(null);
  readonly busy = signal(false);
  /** What people recorded, by kind. */
  readonly reported = computed(() =>
    Object.keys(outcomeKinds)
      .map((kind) => ({
        kind,
        count: (this.report.result()?.rows ?? [])
          .flatMap((row) => row.manual)
          .reduce((sum, entry) => sum + (entry.kind === kind ? entry.count : 0), 0),
      }))
      .filter((total) => total.count)
  );
  /** Whether the product reported anything itself. */
  readonly verified = computed(() => {
    const { visits, signups, activated, first, revenue } = this.totals();
    return !!(visits || signups || activated || first || revenue);
  });
  readonly maxActivations = computed(() =>
    Math.max(1, ...(this.report.result()?.rows.map((r) => r.verifiedActivations) ?? []))
  );
  readonly totals = computed(() => {
    const result = {
      minutes: 0,
      spend: 0,
      visits: 0,
      signups: 0,
      activated: 0,
      first: 0,
      revenue: 0,
      manualRevenue: 0,
    };
    for (const row of this.report.result()?.rows ?? []) {
      result.minutes += row.minutes;
      result.spend += row.spendCents;
      result.visits += row.visits;
      result.signups += row.verifiedSignups;
      result.activated += row.verifiedActivations;
      result.first += row.firstTouchActivations;
      result.revenue += row.verifiedRevenueCents;
      result.manualRevenue += row.manualRevenueCents;
    }
    return result;
  });

  constructor() {
    effect(() => {
      this.query();
      untracked(() => this.editing.set(null));
    });
  }

  go(campaignId?: string) {
    return this.router.navigate(this.p.link('campaigns'), {
      queryParams: { productId: this.p.productId(), campaignId: campaignId || null },
    });
  }

  saved(campaign: Campaign) {
    this.editing.set(null);
    this.campaigns.refresh();
    void this.go(campaign.id);
  }

  planned() {
    this.editing.set(null);
    this.campaigns.refresh();
    this.actions.refresh();
  }

  async remove(campaign: Campaign) {
    const sure = await this.confirm.ask({
      title: `Delete “${campaign.name}”?`,
      message:
        'Its actions and their results stay, without a campaign. Its links keep working, but no longer count visits.',
      confirmLabel: 'Delete campaign',
    });
    if (!sure || this.busy()) return;
    this.busy.set(true);
    try {
      await this.p.delete(`/campaigns/${campaign.id}?revision=${campaign.revision}`);
      this.toast.success('Campaign deleted.');
      await this.go();
    } catch {
      /* The toast says why. */
    } finally {
      this.busy.set(false);
      this.campaigns.refresh();
    }
  }

  retry() {
    if (this.campaigns.error()) this.campaigns.refresh();
    if (this.report.error()) this.report.refresh();
  }

  actionName(id?: string) {
    return this.actions.result()?.find((a) => a.id === id)?.title;
  }
}
