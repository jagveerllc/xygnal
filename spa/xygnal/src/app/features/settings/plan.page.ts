import { TitleCasePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { formatNumber } from '@jagveerllc/platform/i18n';
import { Portfolio } from '@/portfolio';

/** `/w/:slug/settings/plan`: what the workspace's plan includes in Xygnal. */
@Component({
  selector: 'app-plan-page',
  imports: [TitleCasePipe],
  template: `<div class="page">
    <div class="page-header">
      <div>
        <h1 class="page-title">Plan</h1>
        <p class="page-subtitle">
          What the {{ p.workspace.current()?.entitlements?.tier | titlecase }} plan includes here.
        </p>
      </div>
      @if (p.workspace.accountUrl('upgrade'); as upgrade) {
        <div class="page-actions">
          <a class="btn btn-secondary" rel="noreferrer" [href]="upgrade">Upgrade</a>
        </div>
      }
    </div>
    <dl class="card">
      @for (row of limits(); track row.label) {
        <div class="setting setting-inline">
          <dt class="text-sm font-medium text-fg">{{ row.label }}</dt>
          <dd class="text-sm text-fg-2">{{ row.value }}</dd>
        </div>
      }
    </dl>
  </div>`,
})
export class PlanPage {
  readonly p = inject(Portfolio);
  readonly limits = computed(() => {
    const limits = this.p.workspace.current()?.entitlements.limits ?? {};
    const most = (key: string) => (limits[key] == null ? 'Unlimited' : formatNumber(limits[key]));
    const products = this.p.products().filter((item) => !item.isSample).length;
    const hours = limits['source_interval_hours'];
    return [
      {
        label: 'Products',
        value: limits['products'] == null ? 'Unlimited' : `${products} of ${most('products')}`,
      },
      { label: 'Connected sources', value: most('sources') },
      ...(hours
        ? [{ label: 'Sources refresh', value: hours === 1 ? 'Every hour' : `Every ${hours} hours` }]
        : []),
      { label: 'Contacts', value: most('contacts') },
      { label: 'Messages a month', value: most('messages') },
      { label: 'Verified events a month', value: most('events') },
    ];
  });
}
