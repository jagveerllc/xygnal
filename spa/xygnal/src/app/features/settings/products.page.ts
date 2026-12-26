import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Portfolio, Product } from '@/portfolio';
import { ConfirmService, ToastService } from '@jagveerllc/platform/ui';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';
import { DeleteProductDialog } from '../products/delete-product-dialog';
import { MatchingNotice } from '../products/matching-notice';
import { ProductForm } from '../products/product-form';

/** `/w/:slug/settings/products`: what the workspace promotes, and what a good match is. */
@Component({
  selector: 'app-products-page',
  imports: [DeleteProductDialog, MatchingNotice, PanelFocusDirective, ProductForm, RouterLink],
  template: ` <div class="page">
    <div class="page-header">
      <div>
        <h1 class="page-title">Products</h1>
        <p class="page-subtitle">
          What {{ p.workspace.current()?.name }} looks for matches for, and whom it is for.
        </p>
      </div>
      @if (p.workspace.canEdit() && !editing()) {
        <button type="button" class="btn btn-primary" (click)="editing.set('new')">
          Add product
        </button>
      }
    </div>
    @if (editing(); as edit) {
      <section class="card" appPanelFocus aria-labelledby="product-form-title">
        <h2 id="product-form-title" class="section-title mb-4">
          {{ edit === 'new' ? 'Add product' : 'Edit product' }}
        </h2>
        <app-product-form
          [item]="edit === 'new' ? undefined : edit"
          (saved)="saved($event)"
          (cancelled)="editing.set(null)"
        />
      </section>
    } @else {
      <div class="grid gap-3">
        @for (item of p.products(); track item.id) {
          <article class="card">
            <div class="flex items-center gap-3">
              <h2 class="section-title">{{ item.name }}</h2>
              @if (item.isSample) {
                <span class="badge badge-accent">Sample</span>
              }
              @if (p.workspace.canEdit() && !item.isSample) {
                <div class="ml-auto flex gap-2">
                  <button
                    type="button"
                    class="btn btn-secondary btn-sm"
                    (click)="editing.set(item)"
                  >
                    Edit <span class="sr-only">{{ item.name }}</span>
                  </button>
                  @if (p.workspace.canManage()) {
                    <button
                      type="button"
                      class="btn btn-danger-subtle btn-sm"
                      (click)="deleting.set(item)"
                    >
                      Delete <span class="sr-only">{{ item.name }}</span>
                    </button>
                  }
                </div>
              }
            </div>
            @if (item.url) {
              <a [href]="item.url" class="link text-xs" rel="noopener noreferrer" target="_blank"
                >{{ item.url }} <span aria-hidden="true" class="external-arrow"></span
              ></a>
            }
            <dl class="grid grid-cols-[auto_1fr] gap-x-5 gap-y-2 mt-5 text-fg-2">
              <dt class="text-note">Audience</dt>
              <dd>{{ item.audience }}</dd>
              <dt class="text-note">Problem</dt>
              <dd>{{ item.problem }}</dd>
              <dt class="text-note">Goal</dt>
              <dd>{{ item.goal }}</dd>
              @if (item.exclusions) {
                <dt class="text-note">Exclusions</dt>
                <dd>{{ item.exclusions }}</dd>
              }
              @if (item.rule) {
                <dt class="text-note">Good match</dt>
                <dd>{{ item.rule }}</dd>
              }
              @if (item.kit) {
                <dt class="text-note">Facts for drafts</dt>
                <dd class="whitespace-pre-line">{{ item.kit }}</dd>
              }
            </dl>
            <app-matching-notice class="mt-4 block empty:hidden" [productId]="item.id" />
            <div class="flex gap-4 items-center mt-5">
              <a
                [routerLink]="p.link('sources')"
                [queryParams]="{ productId: item.id }"
                class="link"
                >View sources</a
              >
              <a
                [routerLink]="p.link('explore')"
                [queryParams]="{ productId: item.id }"
                class="link"
                >Explore</a
              >
            </div>
          </article>
        } @empty {
          <p class="text-fg-2">No products yet.</p>
        }
      </div>
      @if (hasSamples() && p.workspace.canManage()) {
        <button type="button" class="btn btn-danger-subtle mt-5" (click)="removeSamples()">
          Remove sample products
        </button>
      }
    }
    @if (deleting(); as product) {
      <app-delete-product-dialog
        [product]="product"
        (closed)="deleting.set(null)"
        (deleted)="deleted(product)"
      />
    }
  </div>`,
})
export class ProductsPage {
  readonly p = inject(Portfolio);
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly router = inject(Router);
  readonly editing = signal<Product | 'new' | null>(null);
  readonly deleting = signal<Product | null>(null);
  readonly hasSamples = computed(() => this.p.products().some((p) => p.isSample));
  saved(v: Product) {
    this.editing.set(null);
    this.toast.success('Product saved.');
    if (v.revision === 1)
      void this.router.navigate(this.p.link('sources'), {
        queryParams: { productId: v.id },
      });
  }
  async deleted(product: Product) {
    this.deleting.set(null);
    if (this.p.productId() === product.id) this.p.select('');
    await this.p.reload();
    this.toast.success(product.name + ' deleted.');
  }
  async removeSamples() {
    if (
      !(await this.confirm.ask({
        title: 'Remove sample products?',
        message: 'This removes all sample products and the work saved under them.',
        confirmLabel: 'Remove samples',
      }))
    )
      return;
    try {
      await this.p.delete('/samples');
      this.p.select('');
      await this.p.reload();
      this.toast.success('Sample products removed.');
    } catch {
      /* Error shown by interceptor. */
    }
  }
}
