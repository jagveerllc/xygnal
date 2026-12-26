import { Component, inject, input, output, signal, viewChild } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { DomSanitizer } from '@angular/platform-browser';
import { ActivatedRoute } from '@angular/router';
import { Portfolio } from '@/portfolio';
import { ToastService, trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { bookmarklet } from './capture';
import { ImportResult } from './discovery';
import { WebAddressDirective, WebAddressError } from '@/shared/web-address.directive';

@Component({
  selector: 'app-signal-form',
  imports: [FormsModule, WebAddressDirective, WebAddressError],
  template: `
    <form class="grid gap-4" (ngSubmit)="run()" #f="ngForm">
      <fieldset [disabled]="busy()" class="space-y-3">
        <label class="block"
          ><span class="label">Signal title</span
          ><input
            class="input"
            required
            name="title"
            [(ngModel)]="title"
            maxlength="300"
            placeholder="A game jam is looking for demo judges"
        /></label>
        <label class="block"
          ><span class="label">Observation</span
          ><textarea
            class="textarea"
            name="text"
            [(ngModel)]="text"
            maxlength="4000"
            placeholder="What did you notice?"
          ></textarea>
        </label>
        <label class="block"
          ><span class="label">Original URL (optional)</span
          ><input
            appWebAddress
            #address="ngModel"
            name="url"
            class="input"
            [(ngModel)]="url"
            maxlength="2048"
          /><app-web-address-error [of]="address" /><span class="hint"
            >This is only a reference. Xygnal won’t fetch this page.</span
          ></label
        >
        <label class="block"
          ><span class="label">Deadline (optional)</span
          ><input type="date" name="deadline" class="input" [(ngModel)]="deadline"
        /></label>
      </fieldset>
      <p class="text-note">
        Only add material you have permission to store and share. Workspace members and permitted
        assistants can read imported observations.
      </p>
      <button
        type="submit"
        class="btn btn-primary justify-self-start"
        [disabled]="busy() || f.invalid || !productId()"
      >
        {{ busy() ? 'Adding…' : 'Add signal' }}
      </button>
    </form>
    <details class="mt-5 border-t border-line pt-4">
      <summary class="cursor-pointer">Add from any page</summary>
      <div class="mt-3 grid gap-3 text-fg-2">
        <p>
          Drag this button to your bookmarks bar. On a page worth keeping, select the part that
          matters and click it: this form opens with the title, the address and your selection.
        </p>
        <a
          class="btn btn-secondary justify-self-start"
          [href]="bookmarklet"
          (click)="$event.preventDefault()"
          >Add to Xygnal</a
        >
        <p>
          On Android, install Xygnal from the browser’s menu. It’s then in the share menu of your
          other apps.
        </p>
      </div>
    </details>
  `,
})
export class SignalForm {
  readonly p = inject(Portfolio);
  private readonly toast = inject(ToastService);
  readonly productId = input.required<string>();
  readonly done = output<string>();
  readonly busy = signal(false);
  readonly bookmarklet = inject(DomSanitizer).bypassSecurityTrustUrl(bookmarklet(location.origin));
  /** What a page or another app sent along (see `captureGuard`). */
  private readonly sent = inject(ActivatedRoute).snapshot.queryParamMap;
  title = this.sent.get('title') ?? '';
  text = this.sent.get('text') ?? '';
  url = this.sent.get('url') ?? '';
  deadline = '';
  private readonly form = viewChild(NgForm);
  constructor() {
    trackUnsavedChanges(() => !!this.form()?.dirty);
  }
  async run() {
    if (this.busy() || !this.productId()) return;
    this.busy.set(true);
    try {
      const result = await this.p.post<ImportResult>('/imports', {
        productId: this.productId(),
        format: 'manual',
        preview: false,
        title: this.title,
        text: this.text,
        url: this.url || null,
        deadline: this.deadline || null,
      });
      this.toast.success(
        result.created
          ? 'Signal added.'
          : result.updated
            ? 'You had this one. It’s updated.'
            : 'You already have this one.'
      );
      this.form()?.form.markAsPristine();
      this.done.emit(this.productId());
    } catch {
      /* The error interceptor shows it. The input stays. */
    } finally {
      this.busy.set(false);
    }
  }
}
