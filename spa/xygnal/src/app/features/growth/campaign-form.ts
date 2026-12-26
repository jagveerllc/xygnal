import { Component, inject, input, OnInit, output, signal, viewChild } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { inlineErrors } from '@jagveerllc/platform/http';
import { ToastService, trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { saveError } from '@/core/save-error';
import { Portfolio } from '@/portfolio';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';
import { Campaign } from './types';

@Component({
  selector: 'app-campaign-form',
  imports: [FormsModule, PanelFocusDirective],
  template: `
    <form
      appPanelFocus
      aria-labelledby="campaign-form-title"
      class="card max-w-xl space-y-4"
      ngNativeValidate
      (ngSubmit)="save()"
    >
      <h2 id="campaign-form-title" class="section-title">
        {{ campaign() ? 'Edit campaign' : 'New campaign' }}
      </h2>
      <label class="block"
        ><span class="label">Product</span>
        <select
          class="select"
          name="product"
          required
          [disabled]="!!campaign() || !!p.productId()"
          [(ngModel)]="draft.productId"
        >
          @for (item of p.products(); track item.id) {
            <option [value]="item.id">{{ item.name }}{{ item.isSample ? ' (sample)' : '' }}</option>
          }
        </select>
      </label>
      <label class="block"
        ><span class="label">Campaign name</span>
        <input
          class="input"
          name="name"
          required
          maxlength="140"
          placeholder="Spring workshops"
          [(ngModel)]="draft.name"
        />
      </label>
      <label class="block"
        ><span class="label">What should people do?</span>
        <input
          class="input"
          name="goal"
          required
          maxlength="400"
          placeholder="Publish their first game"
          [(ngModel)]="draft.goal"
        />
      </label>
      @if (error()) {
        <p class="field-error" role="alert">{{ error() }}</p>
      }
      <div class="page-actions">
        <button type="submit" class="btn btn-primary" [disabled]="busy()">Save campaign</button>
        <button class="btn btn-ghost" type="button" [disabled]="busy()" (click)="cancel()">
          Cancel
        </button>
      </div>
    </form>
  `,
})
export class CampaignForm implements OnInit {
  readonly p = inject(Portfolio);
  private readonly toast = inject(ToastService);
  private readonly form = viewChild(NgForm);
  readonly campaign = input<Campaign>();
  readonly saved = output<Campaign>();
  readonly closed = output();
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly unsaved = trackUnsavedChanges(() => !!this.form()?.dirty);
  draft = { productId: '', name: '', goal: '', revision: 0 };

  ngOnInit() {
    this.draft.productId = this.p.productId() ?? this.p.products()[0].id;
    Object.assign(this.draft, this.campaign());
  }

  async cancel() {
    if (await this.unsaved.confirmLeave()) this.closed.emit();
  }

  async save() {
    if (this.busy()) return;
    const id = this.campaign()?.id;
    this.busy.set(true);
    this.error.set('');
    try {
      const campaign = await (id
        ? this.p.put<Campaign>('/campaigns/' + id, this.draft, inlineErrors())
        : this.p.post<Campaign>('/campaigns', this.draft, inlineErrors()));
      this.form()?.form.markAsPristine();
      this.toast.success('Campaign saved.');
      this.saved.emit(campaign);
    } catch (error) {
      const latest = async () =>
        (await this.p.all<Campaign>('/campaigns')).find((item) => item.id === id)!;
      const rebase = (item: Campaign) => (this.draft.revision = item.revision);
      const opened = id ? { revision: this.draft.revision, latest, rebase } : undefined;
      this.error.set(await saveError(error, opened));
    } finally {
      this.busy.set(false);
    }
  }
}
