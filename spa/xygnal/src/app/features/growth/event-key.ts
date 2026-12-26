import { Component, computed, inject, input, signal } from '@angular/core';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import {
  ConfirmService,
  CopyField,
  LoadErrorComponent,
  ToastService,
} from '@jagveerllc/platform/ui';
import { load } from '@/core/load';
import { Portfolio, Product } from '@/portfolio';

interface Key {
  productId: string;
  id: string;
  revision: number;
  issuedAt: string;
}

/** The key that signs the verified events of one product. */
@Component({
  selector: 'app-event-key',
  imports: [CopyField, LoadErrorComponent, RegionDatePipe],
  template: `
    <details class="card mt-5" (toggle)="toggled(panel.open)" #panel>
      <summary class="section-title cursor-pointer">
        Verified events for {{ product().name }}
      </summary>
      <p class="text-note mt-3">
        Use a server-side signing key for consented events at <code>/api/v1/events</code>. This key
        can only submit milestones for this product. Keep it out of the browser.
      </p>
      @if (keys.error()) {
        <app-load-error
          class="block mt-3"
          compact
          message="Couldn’t load the signing key."
          [busy]="keys.busy()"
          (retry)="keys.refresh()"
        />
      } @else if (key(); as key) {
        <p class="mt-3">
          Key ID <code class="code select-all">{{ key.id }}</code>
        </p>
        <p class="hint">Issued {{ key.issuedAt | regionDate: 'dateTime' }}</p>
        @if (secret(); as issued) {
          <div class="mt-4 notice notice-warning flex-col">
            <div>Save the secret now. It’s shown only once.</div>
            <app-copy-field
              class="w-full"
              label="Signing secret"
              [text]="issued.secret"
              testId="event-secret"
            /><button type="button" class="btn btn-ghost btn-sm" (click)="toggled(false)">
              Done
            </button>
          </div>
        }
        <div class="page-actions mt-3">
          <button
            type="button"
            class="btn btn-secondary btn-sm"
            (click)="rotate(key)"
            [disabled]="busy()"
          >
            Rotate key
          </button>
          <button
            type="button"
            class="btn btn-danger-subtle btn-sm"
            (click)="revoke(key)"
            [disabled]="busy()"
          >
            Revoke
          </button>
        </div>
      } @else if (keys.result()) {
        <button type="button" class="btn btn-secondary mt-4" (click)="issue()" [disabled]="busy()">
          Create signing key
        </button>
      }
    </details>
  `,
})
export class EventKey {
  private readonly p = inject(Portfolio);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  readonly product = input.required<Product>();
  readonly busy = signal(false);
  readonly keys = load(() => this.p.get<Key[]>('/event-keys'));
  readonly key = computed(() =>
    this.keys.result()?.find((key) => key.productId === this.product().id)
  );
  private readonly issued = signal<{ id: string; secret: string } | null>(null);
  /** Only right after issuing the key that is shown. */
  readonly secret = computed(() => (this.issued()?.id === this.key()?.id ? this.issued() : null));

  toggled(open: boolean) {
    if (!open) this.issued.set(null);
  }

  issue(revision = 0) {
    const productId = this.product().id;
    return this.change(async () =>
      this.issued.set(await this.p.post('/event-key', { productId, revision }))
    );
  }

  async rotate(key: Key) {
    if (await this.sure('Rotate signing key?', 'Rotate')) await this.issue(key.revision);
  }

  async revoke(key: Key) {
    if (!(await this.sure('Revoke signing key?', 'Revoke'))) return;
    await this.change(async () => {
      await this.p.delete('/event-key/' + key.id + '?revision=' + key.revision);
      this.toast.success('Event key revoked.');
    });
  }

  private sure(title: string, confirmLabel: string) {
    const message = 'The existing key will immediately stop accepting events for this product.';
    return this.confirm.ask({ title, message, confirmLabel });
  }

  private async change(write: () => Promise<void>) {
    if (this.busy()) return;
    this.busy.set(true);
    this.issued.set(null);
    try {
      await write();
    } catch {
      /* The toast says why. */
    } finally {
      this.keys.refresh();
      this.busy.set(false);
    }
  }
}
