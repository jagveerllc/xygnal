import { TitleCasePipe } from '@angular/common';
import { Component, inject, input, OnInit, output, signal, viewChild } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { errorMessage, inlineErrors } from '@jagveerllc/platform/http';
import { ToastService, trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { Portfolio } from '@/portfolio';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';
import { CampaignAction, Outcome, outcomeKinds } from './types';

/** The day in the person's own time zone, as a date field has it. */
const day = (value: Date) =>
  new Date(value.getTime() - value.getTimezoneOffset() * 60_000).toISOString().slice(0, 10);

/** A result the team reports by hand, or a correction of one. */
@Component({
  selector: 'app-outcome-form',
  imports: [FormsModule, PanelFocusDirective, TitleCasePipe],
  template: `
    <form
      appPanelFocus
      aria-labelledby="outcome-form-title"
      class="bg-surface-2 rounded-lg p-4 max-w-xl space-y-4"
      ngNativeValidate
      (ngSubmit)="save()"
    >
      <h4 id="outcome-form-title" class="section-title">
        {{ corrects() ? 'Correct this result' : 'Record a result' }}
      </h4>
      @if (actions().length > 1) {
        <label class="block"
          ><span class="label">Action</span>
          <select class="select" name="action" required [(ngModel)]="outcome.actionId">
            @for (item of actions(); track item.id) {
              <option [value]="item.id">{{ p.name(item.productId) }} · {{ item.title }}</option>
            }
          </select>
        </label>
      }
      <div class="grid sm:grid-cols-3 gap-4">
        <label
          ><span class="label">Result</span>
          <select class="select" name="kind" [(ngModel)]="outcome.kind">
            @for (kind of kinds; track kind[0]) {
              <option [value]="kind[0]">{{ kind[1][0] | titlecase }}</option>
            }
          </select>
        </label>
        <label
          ><span class="label">How many</span>
          <input
            class="input"
            type="number"
            name="count"
            min="1"
            max="1000000"
            required
            [(ngModel)]="outcome.count"
          />
        </label>
        <label
          ><span class="label">When</span>
          <input
            class="input"
            type="date"
            name="date"
            required
            [max]="today"
            [(ngModel)]="outcome.date"
          />
        </label>
        @if (outcome.kind === 'sale' || outcome.kind === 'refund') {
          <label
            ><span class="label">Total in USD</span>
            <input
              class="input"
              type="number"
              step="0.01"
              min="0.01"
              name="amount"
              required
              [(ngModel)]="outcome.amount"
            />
          </label>
        }
      </div>
      <label class="block"
        ><span class="label">Note (optional)</span>
        <textarea
          class="textarea"
          rows="2"
          name="note"
          maxlength="500"
          placeholder="What did they say?"
          [(ngModel)]="outcome.note"
        ></textarea>
      </label>
      <details [open]="!!(outcome.minutes || outcome.spend)">
        <summary class="cursor-pointer text-sm text-fg-2">Time and cost (optional)</summary>
        <div class="grid sm:grid-cols-2 gap-4 mt-3">
          <label
            ><span class="label">Minutes spent</span>
            <input
              class="input"
              type="number"
              name="minutes"
              min="0"
              max="525600"
              [(ngModel)]="outcome.minutes"
            />
          </label>
          <label
            ><span class="label">Spend in USD</span>
            <input
              class="input"
              type="number"
              name="spend"
              step="0.01"
              min="0"
              [(ngModel)]="outcome.spend"
            />
          </label>
        </div>
        <p class="hint">Leave out what you already entered for the action or another result.</p>
      </details>
      @if (error()) {
        <p class="field-error" role="alert">{{ error() }}</p>
      }
      <div class="page-actions">
        <button type="submit" class="btn btn-primary" [disabled]="busy()">
          {{ corrects() ? 'Save correction' : 'Save result' }}
        </button>
        <button class="btn btn-ghost" type="button" [disabled]="busy()" (click)="cancel()">
          Cancel
        </button>
      </div>
    </form>
  `,
})
export class OutcomeForm implements OnInit {
  readonly p = inject(Portfolio);
  private readonly toast = inject(ToastService);
  private readonly form = viewChild(NgForm);
  readonly actions = input.required<CampaignAction[]>();
  readonly corrects = input<Outcome>();
  readonly saved = output();
  readonly closed = output();
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly unsaved = trackUnsavedChanges(() => !!this.form()?.dirty);
  readonly kinds = Object.entries(outcomeKinds);
  readonly today = day(new Date());
  private readonly idempotencyKey = crypto.randomUUID();
  outcome = {
    actionId: '',
    kind: 'reply',
    count: 1,
    date: this.today,
    note: '',
    minutes: 0,
    spend: 0,
    amount: 0,
  };

  ngOnInit() {
    const old = this.corrects();
    if (!old) {
      this.outcome.actionId = this.actions()[0].id;
      return;
    }
    const { actionId, kind, count, note = '', minutes } = old;
    this.outcome = {
      ...{ actionId, kind, count, note, minutes },
      date: day(new Date(old.occurredAt)),
      spend: old.spendCents / 100,
      amount: Math.abs(old.revenueCents) / 100,
    };
  }

  async cancel() {
    if (await this.unsaved.confirmLeave()) {
      this.form()?.form.markAsPristine();
      this.closed.emit();
    }
  }

  async save() {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    const { spend, amount, date, minutes, ...outcome } = this.outcome;
    const hasRevenue = ['sale', 'refund'].includes(outcome.kind);
    const body = {
      ...outcome,
      idempotencyKey: this.idempotencyKey,
      replaces: this.corrects()?.id,
      minutes: minutes || 0,
      spendCents: Math.round((spend || 0) * 100),
      revenueCents: hasRevenue ? Math.round(amount * 100) : 0,
      // Midday, so that it is the same day nearly everywhere. Today is now.
      occurredAt: date === this.today ? null : new Date(date + 'T12:00').toISOString(),
    };
    try {
      await this.p.post('/outcomes', body, inlineErrors());
      this.form()?.form.markAsPristine();
      this.toast.success(this.corrects() ? 'Result corrected.' : 'Result recorded.');
      this.saved.emit();
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
