import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  ConfirmService,
  CopyField,
  LoadErrorComponent,
  ToastService,
} from '@jagveerllc/platform/ui';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';
import { Campaign, CampaignAction } from './types';

interface Link {
  id: string;
  url: string;
  actionId?: string;
  campaignId: string;
}

/** The addresses that attribute visits to one campaign. */
@Component({
  selector: 'app-campaign-links',
  imports: [CopyField, FormsModule, LoadErrorComponent],
  template: `
    <section class="card mt-5">
      <h2 class="section-title">Campaign links</h2>
      <p class="text-note mt-1">
        Send visitors to the registered website. Results only appear when your product reports
        consented events.
      </p>
      <div class="page-actions mt-4">
        <select aria-label="Link to action" class="select sm:max-w-sm" [(ngModel)]="linkAction">
          <option value="">Campaign only</option>
          @for (item of actions(); track item.id) {
            @if (!item.contactId) {
              <option [value]="item.id">{{ item.title }}</option>
            }
          }
        </select>
        <button type="button" class="btn btn-secondary" (click)="create()" [disabled]="busy()">
          Get link
        </button>
      </div>
      @if (links.error()) {
        <app-load-error
          class="block mt-4"
          compact
          message="Couldn’t load the links of this campaign."
          [busy]="links.busy()"
          (retry)="links.refresh()"
        />
      }
      @for (link of links.result(); track link.id) {
        <div class="mt-4 border-t border-line pt-4">
          <app-copy-field
            [label]="actionName(link.actionId) || 'Campaign only'"
            [text]="link.url"
            testId="campaign-link"
          />
          <button
            type="button"
            class="btn btn-ghost btn-sm mt-2"
            [disabled]="busy()"
            (click)="disable(link.id)"
          >
            Stop tracking
            <span class="sr-only">{{ actionName(link.actionId) || 'the campaign' }}</span>
          </button>
        </div>
      }
    </section>
  `,
})
export class CampaignLinks {
  private readonly p = inject(Portfolio);
  private readonly confirm = inject(ConfirmService);
  readonly campaign = input.required<Campaign>();
  readonly actions = input.required<CampaignAction[]>();
  readonly busy = signal(false);
  readonly links = load(() => this.p.all<Link>('/links', { campaignId: this.campaign().id }));
  linkAction = '';

  actionName(id?: string) {
    return this.actions().find((action) => action.id === id)?.title;
  }

  create() {
    const link = { campaignId: this.campaign().id, actionId: this.linkAction || null };
    return this.change(() => this.p.post('/links', link));
  }

  async disable(id: string) {
    const sure = await this.confirm.ask({
      title: 'Stop tracking this link?',
      message:
        'The address keeps working, but later visits are no longer attributed to this campaign.',
      confirmLabel: 'Stop tracking',
    });
    if (sure) await this.change(() => this.p.delete('/links/' + id));
  }

  private async change(write: () => Promise<unknown>) {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await write();
      this.links.refresh();
    } catch {
      /* The toast says why. */
    } finally {
      this.busy.set(false);
    }
  }
}
