import { Component, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { Preview } from './types';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';

/** The last look before something is sent: the exact text, account and recipient, and a box that has to be ticked. */
@Component({
  selector: 'app-action-approval',
  imports: [FormsModule, PanelFocusDirective, RegionDatePipe],
  template: `
    @let action = preview().action;
    <section
      appPanelFocus
      class="card border-accent-line grid gap-3"
      aria-labelledby="approval-title"
    >
      <h3 id="approval-title" class="section-title">Approve this exact delivery</h3>
      <dl class="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
        <dt class="text-fg-3">From</dt>
        <dd>{{ action.author }} · {{ preview().accountId }}</dd>
        @if (preview().recipient) {
          <dt class="text-fg-3">To</dt>
          <dd>{{ preview().recipient }}</dd>
        }
        <dt class="text-fg-3">Through</dt>
        <dd class="break-all">{{ preview().endpoint }}</dd>
      </dl>
      @if (action.subject) {
        <p class="font-medium">{{ action.subject }}</p>
      }
      <p class="bg-surface-2 p-4 rounded-lg whitespace-pre-wrap text-sm">
        {{ preview().finalBody }}
      </p>
      <p class="text-note">
        Queues one {{ action.channel === 'resend' ? 'email' : 'post' }} now. This preview expires
        {{ preview().expiresAt | regionDate: 'dateTime' }}. If delivery can’t start within 30
        minutes, the approval expires.
      </p>
      <label class="flex gap-3 items-start text-sm"
        ><input type="checkbox" class="checkbox mt-0.5" [(ngModel)]="checked" />I’ve checked the
        account, audience, content and applicable rules.</label
      >
      <div class="page-actions">
        <button
          type="button"
          class="btn btn-primary"
          [disabled]="busy() || !ready() || !checked()"
          (click)="approved.emit()"
        >
          Approve and send now
        </button>
        <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="closed.emit()">
          Go back
        </button>
      </div>
    </section>
  `,
})
export class ActionApproval {
  readonly preview = input.required<Preview>();
  readonly busy = input(false);
  /** The image, if there is one, is on the page. */
  readonly ready = input(true);
  readonly approved = output();
  readonly closed = output();
  readonly checked = signal(false);
}
