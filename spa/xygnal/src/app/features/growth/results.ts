import { Component, computed, inject, input, output, signal } from '@angular/core';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { ConfirmService, LoadErrorComponent } from '@jagveerllc/platform/ui';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';
import { OutcomeForm } from './outcome-form';
import { CampaignAction, effortText, Outcome, outcomeText } from './types';

/** What people reported by hand, one by one, with what each entry said before it was corrected. */
@Component({
  selector: 'app-results',
  imports: [LoadErrorComponent, OutcomeForm, RegionDatePipe],
  template: `
    <div class="section-header">
      <h3 class="section-title">Recorded results</h3>
      @if (canRecord() && !editing()) {
        <button type="button" class="btn btn-secondary btn-sm" (click)="editing.set('new')">
          Record a result
        </button>
      }
    </div>
    @if (editing(); as entry) {
      <app-outcome-form
        class="block my-3"
        [actions]="actions()"
        [corrects]="entry === 'new' ? undefined : entry"
        (saved)="saved()"
        (closed)="editing.set(null)"
      />
    }
    @if (outcomes.error()) {
      <app-load-error
        compact
        message="Couldn’t load the results."
        [busy]="outcomes.busy()"
        (retry)="outcomes.refresh()"
      />
    }
    @for (row of current(); track row.id) {
      <article class="border-t border-line py-3">
        <div class="flex flex-wrap items-baseline justify-between gap-x-4">
          <p>
            <strong class="font-medium">{{ text(row) }}</strong>
            <span class="text-note">
              · {{ row.occurredAt | regionDate }}
              @if (actions().length > 1) {
                · {{ row.action }}
              }
            </span>
          </p>
          @if (p.workspace.canEdit()) {
            <p class="flex gap-4 text-sm">
              <button type="button" class="link" [disabled]="busy()" (click)="editing.set(row)">
                Correct<span class="sr-only"> {{ text(row) }}</span>
              </button>
              <button type="button" class="link" [disabled]="busy()" (click)="remove(row)">
                Remove<span class="sr-only"> {{ text(row) }}</span>
              </button>
            </p>
          }
        </div>
        @if (row.note) {
          <p class="text-fg-2 whitespace-pre-wrap">{{ row.note }}</p>
        }
        @if (effort(row.minutes, row.spendCents, row.revenueCents); as effort) {
          <p class="text-note">{{ effort }}</p>
        }
        @for (old of earlier(row.id); track old.id) {
          <p class="text-note">
            Before {{ old.replacedAt | regionDate: 'dateTime' }}: {{ text(old) }},
            {{ old.occurredAt | regionDate }}{{ old.note ? '. ' + old.note : '' }}
          </p>
        }
      </article>
    } @empty {
      @if (outcomes.result() && !editing()) {
        <p class="text-note">{{ empty() }}</p>
      }
    }
    @if (removed().length) {
      <details class="border-t border-line pt-3">
        <summary class="cursor-pointer text-note">Removed ({{ removed().length }})</summary>
        @for (row of removed(); track row.id) {
          <p class="text-note mt-2">
            {{ text(row) }}, {{ row.occurredAt | regionDate }}. Removed
            {{ row.replacedAt | regionDate: 'dateTime' }}.
          </p>
        }
      </details>
    }
  `,
})
export class Results {
  readonly p = inject(Portfolio);
  private readonly confirm = inject(ConfirmService);
  /** Whose results: `actionId`, `opportunityId`, `campaignId` or `productId`, and `from` a time on. */
  readonly of = input.required<Record<string, string | null | undefined>>();
  /** What a result can be recorded for. */
  readonly actions = input.required<CampaignAction[]>();
  readonly empty = input('None yet.');
  readonly changed = output();
  readonly text = outcomeText;
  readonly effort = effortText;

  // All of them: a correction names an entry that can be on any page.
  readonly outcomes = load(() => this.p.all<Outcome>('/outcomes', this.of()));
  readonly current = computed(() => this.outcomes.result()?.filter((o) => !o.replacedAt) ?? []);
  readonly removed = computed(
    () => this.outcomes.result()?.filter((o) => o.replacedAt && !o.replacedBy) ?? []
  );
  readonly canRecord = computed(() => this.p.workspace.canEdit() && this.actions().length > 0);
  readonly editing = signal<'new' | Outcome | null>(null);
  readonly busy = signal(false);

  /** The newest first. */
  earlier(id: string): Outcome[] {
    const before = this.outcomes.result()?.find((o) => o.replacedBy === id);
    return before ? [before, ...this.earlier(before.id)] : [];
  }

  saved() {
    this.editing.set(null);
    this.outcomes.refresh();
    this.changed.emit();
  }

  async remove(row: Outcome) {
    const sure = await this.confirm.ask({
      title: 'Remove this result?',
      message: 'It no longer counts. The history keeps what it said.',
      confirmLabel: 'Remove',
    });
    if (!sure) return;
    this.busy.set(true);
    try {
      await this.p.delete('/outcomes/' + row.id);
    } catch {
      /* The toast says why. */
    } finally {
      this.busy.set(false);
      this.saved();
    }
  }
}
