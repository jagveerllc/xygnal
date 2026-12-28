import { Component, computed, effect, inject, signal } from '@angular/core';
import { DomSanitizer, SafeHtml } from '@angular/platform-browser';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Portfolio } from '@/portfolio';
import { load } from '@/core/load';
import { Ai } from '@/core/ai';
import { ModelSelect } from '@jagveerllc/platform/shell';
import { LoadErrorComponent } from '@jagveerllc/platform/ui';

interface Access {
  enabled: boolean;
  /** Why research is off. */
  reason: string | null;
  /** Research is off because the plan doesn't include it. */
  upgrade: boolean;
  /** Where to buy research, when it is sold separately and the person doesn't have it. */
  offer: string | null;
  /** Questions left today, or null where usage is unlimited. */
  remaining: number | null;
  maxLength: number;
}

interface Answer {
  answer: string;
  grounded: boolean;
  citations: { title: string; url: string }[];
  suggestionsHtml?: string;
}
@Component({
  selector: 'app-research',
  imports: [FormsModule, LoadErrorComponent, ModelSelect, RouterLink],
  template: `
    <div class="grid gap-6 lg:grid-cols-[minmax(0,1fr)_18rem]">
      <div>
        <h2 class="subhead">Web research</h2>
        <p class="page-subtitle">Ask Gemini a question with Google Search.</p>
        @if (access.error()) {
          <app-load-error
            class="mt-5 block"
            compact
            message="Couldn’t check whether research is available."
            [busy]="access.busy()"
            (retry)="access.refresh()"
          />
        } @else if (access.result(); as a) {
          @if (!a.enabled) {
            <p class="notice notice-info mt-5">
              {{ a.reason }}
              @if (a.upgrade && p.workspace.accountUrl('upgrade'); as link) {
                <a class="link" [href]="link">Upgrade</a>
              }
              @if (a.offer; as link) {
                <a class="link" [href]="link">View research access</a>
              }
            </p>
          } @else if (!own().length) {
            <div class="empty-state panel mt-5">
              <h3 class="empty-title">Add one of your own products first</h3>
              <p class="empty-text">
                Web research runs for a product of yours. Sample products can’t use it.
              </p>
              <a class="btn btn-secondary mt-4" [routerLink]="p.link('settings/products')"
                >Manage products</a
              >
            </div>
          } @else {
            <form class="card mt-5 space-y-4" (ngSubmit)="search()">
              <label class="block"
                ><span class="label">Product</span>
                <select
                  class="select"
                  name="product"
                  [ngModel]="productId()"
                  (ngModelChange)="productId.set($event)"
                  [disabled]="busy()"
                  required
                >
                  <option value="">Select a product</option>
                  @for (v of own(); track v.id) {
                    <option [value]="v.id">{{ v.name }}</option>
                  }
                </select>
              </label>
              <label class="block"
                ><span class="label">Question sent to Gemini</span>
                <textarea
                  name="query"
                  class="textarea"
                  [maxlength]="a.maxLength"
                  required
                  [disabled]="busy()"
                  [(ngModel)]="query"
                  placeholder="Which game jams welcome people submitting their first browser game?"
                ></textarea>
                <span class="hint block"
                  >Ask only public questions. Xygnal sends what you type with a fixed instruction to
                  keep the search short. It adds no product or workspace details.</span
                >
              </label>
              <div class="flex flex-wrap items-center justify-between gap-3">
                <span class="text-note">
                  @if (a.remaining !== null) {
                    {{ a.remaining }} {{ a.remaining === 1 ? 'question' : 'questions' }} left today
                    ·
                  }
                  Each uses up to &#36;{{ ai.questionCost() }} of this workspace’s usage
                </span>
                <span class="flex max-w-full gap-2">
                  <app-model-select [disabled]="busy()" />
                  <button
                    type="submit"
                    [disabled]="!productId() || !query.trim() || busy() || a.remaining === 0"
                    class="btn btn-primary shrink-0"
                  >
                    {{ busy() ? 'Searching…' : 'Search the web' }}
                  </button>
                </span>
              </div>
            </form>
          }
        } @else {
          <span role="status">Checking allowance…</span>
        }
        @if (answer(); as a) {
          <section class="mt-6" aria-live="polite">
            <div class="section-header">
              <h3 class="section-title">Gemini response</h3>
              <button type="button" class="btn btn-sm btn-secondary" (click)="clear()">
                Clear
              </button>
            </div>
            @if (!a.grounded) {
              <p class="notice notice-warning mb-4">
                This answer was generated without verified Google Search sources.
              </p>
            }
            <p class="whitespace-pre-wrap">{{ a.answer }}</p>
            @if (a.citations.length) {
              <ol class="my-4 list-decimal pl-6">
                @for (c of a.citations; track $index) {
                  <li>
                    <a [href]="c.url" class="link" rel="noopener noreferrer" target="_blank"
                      >{{ c.title || c.url }} <span aria-hidden="true" class="external-arrow"></span
                    ></a>
                  </li>
                }
              </ol>
            }
            @if (suggestions(); as html) {
              <iframe
                title="Google Search suggestions"
                class="w-full mt-4 border-0"
                sandbox="allow-popups allow-popups-to-escape-sandbox"
                referrerpolicy="no-referrer"
                [srcdoc]="html"
              ></iframe>
            }
          </section>
        }
      </div>
      <aside>
        <p class="section-title">Private to this session</p>
        <p class="mt-2 text-fg-2">
          Results disappear when you leave. They aren’t saved to signals, contact records or
          exports.
        </p>
        <p class="mt-3 text-note">
          One prompt can run several searches and use model tokens. Verify suggestions on the
          original site.
        </p>
      </aside>
    </div>
  `,
})
export class Research {
  readonly p = inject(Portfolio);
  private readonly sandbox = inject(DomSanitizer);
  readonly ai = inject(Ai);
  readonly access = load(() => this.p.get<Access>('/research'));
  readonly busy = signal(false);
  readonly answer = signal<Answer | null>(null);
  readonly productId = signal('');
  /** Sample products can't run web research (the API answers 404), so only the workspace's own are offered. */
  readonly own = computed(() => this.p.products().filter((v) => !v.isSample));
  private version = 0;
  query = '';
  constructor() {
    effect(() => {
      const current = this.p.productId();
      const own = this.own();
      this.productId.set(own.some((v) => v.id === current) ? current! : (own[0]?.id ?? ''));
    });
    effect(() => {
      this.productId();
      this.clear();
    });
  }
  clear() {
    this.version++;
    this.answer.set(null);
    this.query = '';
  }
  readonly suggestions = computed<SafeHtml | null>(() => {
    const html = this.answer()?.suggestionsHtml;
    if (!html) return null;
    // Google's supplied component includes style and SVG. Keep it exclusively in an
    // opaque-origin iframe without script, cookies, forms, top navigation or network resources.
    const policy =
      '<meta http-equiv="Content-Security-Policy" content="default-src \'none\'; style-src \'unsafe-inline\'; img-src data:; form-action \'none\'; base-uri \'none\'"><meta name="referrer" content="no-referrer">';
    return this.sandbox.bypassSecurityTrustHtml(policy + html);
  });
  async search() {
    const a = this.access.result();
    if (this.busy() || !a?.enabled || a.remaining === 0 || !this.productId() || !this.query.trim())
      return;
    this.answer.set(null);
    this.busy.set(true);
    const version = ++this.version;
    try {
      const result = await this.p.post<Answer>('/research', {
        productId: this.productId(),
        query: this.query,
        model: this.ai.requested(),
      });
      if (version === this.version) this.answer.set(result);
    } catch {
      /* The error interceptor shows it. */
    } finally {
      this.busy.set(false);
      this.access.refresh();
    }
  }
}
