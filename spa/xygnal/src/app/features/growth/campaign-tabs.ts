import { Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Portfolio } from '@/portfolio';

/** From the campaigns to the report about everything, and back. */
@Component({
  selector: 'app-campaign-tabs',
  imports: [RouterLink],
  template: `
    <nav class="flex gap-x-5 mb-6 border-b border-line" aria-label="Campaigns and report">
      @for (tab of tabs; track tab.label) {
        <a
          class="pb-2 border-b-2 text-[13px] sm:text-sm"
          [class]="
            tab.label === current()
              ? 'border-accent text-accent-fg'
              : 'border-transparent text-fg-2 hover:text-fg'
          "
          [attr.aria-current]="tab.label === current() ? 'page' : null"
          [routerLink]="tab.link"
          [queryParams]="{ productId: p.productId() }"
          >{{ tab.label }}</a
        >
      }
    </nav>
  `,
})
export class CampaignTabs {
  readonly p = inject(Portfolio);
  readonly current = input.required<string>();
  readonly tabs = [
    { label: 'Campaigns', link: this.p.link('campaigns') },
    { label: 'Report', link: [...this.p.link('campaigns'), 'report'] },
  ];
}
