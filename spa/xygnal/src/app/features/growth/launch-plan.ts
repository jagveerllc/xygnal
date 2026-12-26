import { Component, computed, inject, input, OnInit, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { errorMessage, inlineErrors, problemCode } from '@jagveerllc/platform/http';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { Page } from '@jagveerllc/platform/lists';
import { ModelSelect } from '@jagveerllc/platform/shell';
import { LoadErrorComponent, ToastService, trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { Ai } from '@/core/ai';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';
import { Opportunity } from '../discovery/discovery';
import { Campaign } from './types';

/** The kinds of places a launch goes to, with how many days before it each one needs to hear from you. */
const steps = [
  { kind: 'podcast', label: 'Podcasts', title: 'Pitch', before: 28, when: '4 weeks before' },
  { kind: 'newsletter', label: 'Newsletters', title: 'Pitch', before: 21, when: '3 weeks before' },
  { kind: 'launch', label: 'Places to launch', title: 'Submit to', before: 0, when: 'on the day' },
  { kind: 'group', label: 'Communities', title: 'Share it with', before: 0, when: 'on the day' },
];

const noon = (day: string) => new Date(day + 'T12:00');
const moved = (date: Date, days: number) => {
  const result = new Date(date);
  result.setDate(result.getDate() + days);
  return result;
};

/** When to approach a place: never in the past, and not after its own deadline. */
export function dueOn(launch: string, before: number, deadline?: string, now = new Date()) {
  const wanted = moved(noon(launch), -before);
  const last = deadline ? noon(deadline) : wanted;
  const due = wanted < last ? wanted : last;
  return due > now ? due : moved(now, 1);
}

/** The date of a launch and one action for each place that should hear of it. */
@Component({
  selector: 'app-launch-plan',
  imports: [FormsModule, LoadErrorComponent, ModelSelect, PanelFocusDirective, RegionDatePipe],
  template: `
    <form
      appPanelFocus
      aria-labelledby="launch-title"
      class="card max-w-2xl grid gap-5"
      ngNativeValidate
      (ngSubmit)="save()"
    >
      <div>
        <h2 id="launch-title" class="section-title">
          {{ campaign().launchOn ? 'Change the launch' : 'Plan a launch' }}
        </h2>
        <p class="text-note mt-1">
          Choose the day and who should hear of it. Each place becomes an action with a due date.
        </p>
      </div>
      <label class="sm:max-w-60"
        ><span class="label">Launch day</span>
        <input
          class="input"
          type="date"
          name="day"
          required
          [min]="today"
          [disabled]="busy()"
          [(ngModel)]="day"
        />
        @if (campaign().launchOn) {
          <span class="hint">The due dates of open actions move along.</span>
        }
      </label>
      @if (places.error()) {
        <app-load-error
          compact
          message="Couldn’t load the places."
          [busy]="places.busy()"
          (retry)="places.refresh()"
        />
      } @else if (places.result(); as groups) {
        @for (group of groups; track group.kind) {
          <fieldset [disabled]="busy()">
            <legend class="label">
              {{ group.label }} <span class="text-fg-3 font-normal">· {{ group.when }}</span>
            </legend>
            @for (place of group.items; track place.id) {
              <label class="flex items-start gap-3 py-2">
                <input
                  type="checkbox"
                  class="checkbox mt-1"
                  [name]="place.id"
                  [checked]="chosen().has(place.id)"
                  (change)="toggle(place.id)"
                />
                <span class="min-w-0">
                  <span class="block font-medium">{{ place.title }}</span>
                  <span class="block text-note line-clamp-2">
                    @if (place.deadline) {
                      Closes {{ place.deadline | regionDate }}.
                    }
                    {{ place.text }}
                  </span>
                </span>
              </label>
            }
          </fieldset>
        } @empty {
          <p class="text-note">
            No matching places without an action. Add the starter directory under Sources, or make
            the product’s audience and problem more specific.
          </p>
        }
      } @else {
        <p role="status">Loading places…</p>
      }
      @if (ai.drafts() && chosen().size) {
        <div class="panel p-4 grid gap-3">
          <label class="flex items-start gap-3">
            <input
              type="checkbox"
              class="checkbox mt-1"
              name="ai"
              [disabled]="busy()"
              [(ngModel)]="write"
            />
            <span>
              Write a first version of each message with AI
              <span class="text-note block"
                >Sends each place and this product’s profile to {{ ai.recipient }}. Up to &#36;{{
                  cost()
                }}
                of this workspace’s usage.</span
              >
            </span>
          </label>
          @if (write()) {
            <app-model-select [disabled]="busy()" />
          }
        </div>
      }
      @if (error()) {
        <p class="field-error" role="alert">{{ error() }}</p>
      }
      <div class="page-actions items-center">
        <button type="submit" class="btn btn-primary" [disabled]="busy() || places.loading()">
          {{ chosen().size ? 'Make the plan' : 'Save the day' }}
        </button>
        <button type="button" class="btn btn-ghost" [disabled]="busy()" (click)="closed.emit()">
          Cancel
        </button>
        <span role="status" class="text-note">{{ progress() }}</span>
      </div>
    </form>
  `,
})
export class LaunchPlan implements OnInit {
  readonly p = inject(Portfolio);
  readonly ai = inject(Ai);
  private readonly toast = inject(ToastService);
  readonly campaign = input.required<Campaign>();
  /** Saved or canceled. A part of the plan can be saved after a cancel too. */
  readonly closed = output();
  readonly today = new Date().toLocaleDateString('sv');
  readonly day = signal('');
  readonly write = signal(false);
  readonly chosen = signal<ReadonlySet<string>>(new Set());
  readonly busy = signal(false);
  readonly progress = signal('');
  readonly error = signal('');
  /** The campaign with the day that was saved, when adding the places failed after it. */
  private latest?: Campaign;

  readonly places = load(async () => {
    const productId = this.campaign().productId;
    const groups = await Promise.all(
      steps.map(async (step) => {
        const query = { productId, kind: step.kind, status: 'active', limit: 50 };
        const { items } = await this.p.get<Page<Opportunity>>('/opportunities', query);
        return { ...step, items: items.filter((item) => !item.progress) };
      })
    );
    const found = groups.filter((group) => group.items.length);
    const good = found
      .flatMap((group) => group.items)
      .filter((item) => item.status === 'qualified' || item.recommendation === 'act');
    this.chosen.set(new Set(good.map((item) => item.id)));
    return found;
  });
  readonly cost = computed(() => (this.chosen().size * Number(this.ai.draftCost())).toFixed(2));

  constructor() {
    trackUnsavedChanges(() => this.busy());
  }

  ngOnInit() {
    this.day.set(this.campaign().launchOn ?? '');
  }

  toggle(id: string) {
    const chosen = new Set(this.chosen());
    if (!chosen.delete(id)) chosen.add(id);
    this.chosen.set(chosen);
  }

  async save() {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const launchOn = this.day();
      let campaign = this.latest ?? this.campaign();
      if (campaign.launchOn !== launchOn) {
        const body = { ...campaign, launchOn };
        campaign = await this.p.put<Campaign>('/campaigns/' + body.id, body, inlineErrors());
        this.latest = campaign;
      }
      await this.add(launchOn);
      this.toast.success('Launch saved.');
      this.closed.emit();
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
      this.progress.set('');
    }
  }

  /** One after the other. What is done leaves the choice, so that another try goes on from there. */
  private async add(launchOn: string) {
    const { id: campaignId, productId } = this.campaign();
    const chosen = (this.places.result() ?? []).flatMap((step) =>
      step.items.filter(({ id }) => this.chosen().has(id)).map((place) => ({ step, place }))
    );
    for (const [index, { step, place }] of chosen.entries()) {
      this.progress.set(`Adding ${index + 1} of ${chosen.length}…`);
      const body = this.write()
        ? (
            await this.p.post<{ text: string }>(
              `/opportunities/${place.id}/draft`,
              { note: `The launch is on ${launchOn}.`, model: this.ai.requested() },
              inlineErrors()
            )
          ).text
        : this.p.products().find((p) => p.id === productId)?.kit;
      const action = {
        productId,
        campaignId,
        opportunityId: place.id,
        title: `${step.title} ${place.title}`.slice(0, 160),
        body,
        destination: place.url,
        channel: 'manual',
        currency: 'USD',
        cost: 0,
        ownerId: this.p.team.me(),
        dueAt: dueOn(launchOn, step.before, place.deadline).toISOString(),
      };
      try {
        await this.p.post('/actions', action, inlineErrors());
      } catch (error) {
        // Somebody else just added it.
        if (problemCode(error) !== 'action-exists') throw error;
      }
      if (place.status === 'new') {
        const review = {
          decision: 'qualify',
          reason: 'Part of a launch.',
          revision: place.revision,
        };
        await this.p.post(`/opportunities/${place.id}/review`, review, inlineErrors());
      }
      this.toggle(place.id);
    }
  }
}
