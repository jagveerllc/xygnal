import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { errorMessage, inlineErrors } from '@jagveerllc/platform/http';
import { Dialog } from '@jagveerllc/platform/ui';
import { Portfolio, Product } from '@/portfolio';

/** Deletes a product and everything under it, once its name has been typed. */
@Component({
  selector: 'app-delete-product-dialog',
  imports: [FormsModule, Dialog],
  template: `
    <app-dialog
      heading="Delete {{ product().name }}?"
      panelClass="max-w-md"
      [busy]="busy()"
      (closed)="closed.emit()"
    >
      <form class="contents" (ngSubmit)="submit()">
        <div class="dialog-body space-y-4">
          <p class="text-fg-2">
            This permanently deletes the product with its sources, opportunities, actions,
            campaigns, results and contacts. Messages waiting to be sent are canceled. Who opted out
            of emails stays opted out. This can’t be undone.
          </p>
          <label class="block"
            ><span class="label">Type {{ product().name }} to confirm</span>
            <input
              name="confirmation"
              class="input"
              type="text"
              autocomplete="off"
              autocapitalize="off"
              spellcheck="false"
              [ngModel]="typed()"
              (ngModelChange)="typed.set($event)"
            />
          </label>
          @if (error()) {
            <p class="field-error" role="alert">{{ error() }}</p>
          }
        </div>
        <div class="dialog-footer">
          <button type="button" class="btn btn-ghost" [disabled]="busy()" (click)="closed.emit()">
            Cancel
          </button>
          <button type="submit" class="btn btn-danger" [disabled]="busy() || !confirmed()">
            {{ busy() ? 'Deleting…' : 'Delete product' }}
          </button>
        </div>
      </form>
    </app-dialog>
  `,
})
export class DeleteProductDialog {
  private readonly portfolio = inject(Portfolio);
  readonly product = input.required<Product>();
  readonly closed = output<void>();
  readonly deleted = output<void>();
  readonly typed = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly confirmed = computed(() => this.typed().trim() === this.product().name.trim());

  async submit() {
    if (this.busy() || !this.confirmed()) return;
    const { id, revision } = this.product();
    this.busy.set(true);
    this.error.set('');
    try {
      await this.portfolio.delete(`/products/${id}?revision=${revision}`, inlineErrors());
      this.deleted.emit();
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
