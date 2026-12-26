import { Component, inject, signal } from '@angular/core';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { ConfirmService, CopyField, LoadErrorComponent } from '@jagveerllc/platform/ui';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';

interface Link {
  createdAt: string;
  /** Only in the answer that made it. */
  url?: string;
}

/** The private address through which the person's own calendar shows this workspace's dates. */
@Component({
  selector: 'app-calendar-link',
  imports: [CopyField, LoadErrorComponent, RegionDatePipe],
  template: `
    <h2 class="section-title">Your calendar</h2>
    <p class="text-fg-2 my-3">
      Subscribe to this address in Google Calendar, Outlook or Apple Calendar. It shows the
      deadlines of qualified opportunities and your due actions, and those that nobody has taken.
    </p>
    @if (link.error()) {
      <app-load-error
        compact
        message="Couldn’t load your calendar address."
        [busy]="link.busy()"
        (retry)="link.refresh()"
      />
    } @else if (!link.loading()) {
      @if (link.result(); as made) {
        @if (made.url; as url) {
          <p class="notice notice-warning mb-3">
            Copy it now, it’s shown only once. Anyone who has it can read these dates.
          </p>
          <app-copy-field
            class="block mb-4"
            label="Calendar address"
            [text]="url"
            testId="calendar-url"
          />
        } @else {
          <p class="text-note mb-3">You made an address on {{ made.createdAt | regionDate }}.</p>
        }
        <div class="page-actions">
          <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="replace()">
            Make a new address
          </button>
          <button type="button" class="btn btn-ghost" [disabled]="busy()" (click)="remove()">
            Turn it off
          </button>
        </div>
      } @else {
        <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="create()">
          Make an address
        </button>
      }
    }
  `,
})
export class CalendarLink {
  private readonly p = inject(Portfolio);
  private readonly confirm = inject(ConfirmService);
  readonly link = load(() => this.p.get<Link | null>('/calendar'));
  readonly busy = signal(false);

  create() {
    return this.change(() => this.p.post<Link>('/calendar'));
  }

  async replace() {
    const sure = await this.confirm.ask({
      title: 'Make a new address?',
      message: 'Calendars that use the present one stop getting updates.',
      confirmLabel: 'Make a new address',
      destructive: false,
    });
    if (sure) await this.create();
  }

  remove() {
    return this.change(async () => {
      await this.p.delete('/calendar');
      return null;
    });
  }

  private async change(write: () => Promise<Link | null>) {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      this.link.set(await write());
    } catch {
      /* The error interceptor shows it. */
    } finally {
      this.busy.set(false);
    }
  }
}
