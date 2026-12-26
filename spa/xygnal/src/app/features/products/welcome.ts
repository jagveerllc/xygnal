import { Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Portfolio, Product } from '@/portfolio';
import { ProductForm } from './product-form';
import { SignalArt } from './signal-art';

@Component({
  selector: 'app-welcome',
  imports: [ProductForm, SignalArt],
  template: ` <section
    class="grid gap-7 lg:grid-cols-[1fr_1.08fr] lg:items-center lg:gap-16 lg:py-8"
  >
    <div class="min-w-0">
      <p class="section-kicker">Welcome to Xygnal</p>
      <h1 class="mt-3 font-display font-semibold leading-[1.1] tracking-tight text-3xl sm:text-5xl">
        Find the people who <span class="text-accent-fg">need your work.</span>
      </h1>
      <p class="mt-4 max-w-lg text-fg-2 text-[15px] leading-relaxed">
        Describe what you’re building. Xygnal will match your audience to events, communities and
        requests in the sources you choose.
      </p>
      <app-signal-art class="hidden lg:block -mx-8 mt-3" />
      @if (p.workspace.canManage()) {
        <div class="mt-5 flex flex-wrap items-center gap-x-4 gap-y-2">
          <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="samples()">
            {{ busy() ? 'Loading…' : 'Try sample products' }}<span aria-hidden="true">→</span>
          </button>
          <span class="text-note">Two made-up products, with real events and communities.</span>
        </div>
        <p class="hint">Remove the samples anytime in Settings.</p>
      }
    </div>
    @if (p.workspace.canEdit()) {
      <section class="card min-w-0 sm:p-7">
        <h2 class="subhead mb-5">Add your first product</h2>
        <app-product-form [first]="true" (saved)="saved($event)" />
      </section>
    } @else {
      <p class="notice notice-info">Ask a workspace member to add a product.</p>
    }
  </section>`,
})
export class Welcome {
  readonly p = inject(Portfolio);
  private readonly router = inject(Router);
  readonly busy = signal(false);
  async samples() {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await this.p.post('/samples');
      await this.p.reload();
    } catch {
      /* The global HTTP interceptor reports the error. */
    } finally {
      this.busy.set(false);
    }
  }
  saved(product: Product) {
    void this.router.navigate(this.p.link('sources'), {
      queryParams: { productId: product.id },
    });
  }
}
