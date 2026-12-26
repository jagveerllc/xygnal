import { Component, inject, input, OnInit, output, signal, viewChild } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { inlineErrors } from '@jagveerllc/platform/http';
import { trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { saveError } from '@/core/save-error';
import { Portfolio } from '@/portfolio';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';
import { Source } from './discovery';

/** What an admin can change about a connected source. Its address stays: another address is another source. */
@Component({
  selector: 'app-source-edit',
  imports: [FormsModule, PanelFocusDirective],
  template: `
    <form
      appPanelFocus
      #f="ngForm"
      class="grid gap-3 mt-3"
      [attr.aria-label]="'Edit ' + source().name"
      (ngSubmit)="save()"
    >
      <label
        ><span class="label">Name</span
        ><input class="input" name="name" required maxlength="100" [(ngModel)]="name"
      /></label>
      @if (source().expiresAt) {
        <label
          ><span class="label">Keep for this many days from now (optional)</span
          ><input
            class="input"
            name="days"
            type="number"
            min="1"
            max="365"
            placeholder="Leave empty to keep the current end date"
            [(ngModel)]="days"
        /></label>
      }
      @if (source().kind !== 'feedback') {
        <label class="flex items-start gap-2"
          ><input
            class="checkbox mt-1"
            type="checkbox"
            name="export"
            [(ngModel)]="allowExport"
          />Show what this source brings to permitted assistants and API keys, and in the
          workspace’s channel.</label
        >
      }
      @if (error()) {
        <p class="field-error" role="alert">{{ error() }}</p>
      }
      <div class="flex gap-2">
        <button
          type="submit"
          class="btn btn-primary btn-sm"
          [disabled]="busy() || f.invalid || !name.trim()"
        >
          Save changes
        </button>
        <button
          type="button"
          class="btn btn-ghost btn-sm"
          [disabled]="busy()"
          (click)="closed.emit()"
        >
          Cancel
        </button>
      </div>
    </form>
  `,
})
export class SourceEdit implements OnInit {
  private readonly p = inject(Portfolio);
  private readonly form = viewChild(NgForm);
  readonly source = input.required<Source>();
  readonly closed = output();
  readonly busy = signal(false);
  readonly error = signal('');
  name = '';
  days: number | null = null;
  allowExport = false;
  private revision = 0;

  constructor() {
    trackUnsavedChanges(() => !!this.form()?.dirty);
  }
  ngOnInit() {
    const { name, allowExport, revision } = this.source();
    Object.assign(this, { name, allowExport, revision });
  }
  async save() {
    if (this.busy()) return;
    const { id } = this.source();
    this.busy.set(true);
    this.error.set('');
    try {
      const change = {
        revision: this.revision,
        name: this.name,
        allowExport: this.allowExport,
        retentionDays: this.days,
      };
      await this.p.put('/sources/' + id, change, inlineErrors());
      this.form()?.form.markAsPristine();
      this.closed.emit();
    } catch (error) {
      this.error.set(
        await saveError(error, {
          revision: this.revision,
          latest: async () =>
            (await this.p.all<Source>('/sources')).find((source) => source.id === id)!,
          rebase: (latest) => (this.revision = latest.revision),
        })
      );
    } finally {
      this.busy.set(false);
    }
  }
}
