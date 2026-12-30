import { Component, inject, input, OnInit, output, signal, viewChild } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { Portfolio, Product } from '@/portfolio';
import { inlineErrors } from '@jagveerllc/platform/http';
import { trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { Ai, CONFIG, dollars } from '@/core/ai';
import { saveError } from '@/core/save-error';
import { WebAddressDirective, WebAddressError } from '@/shared/web-address.directive';

type Profile = Pick<Product, 'name' | 'audience' | 'problem' | 'goal'>;

@Component({
  selector: 'app-product-form',
  imports: [FormsModule, WebAddressDirective, WebAddressError],
  template: `
    <form #f="ngForm" (ngSubmit)="submit()" class="grid gap-4">
      <div class="grid gap-4 sm:grid-cols-2">
        <label class="block"
          ><span class="label">Product name</span
          ><input
            class="input"
            name="name"
            required
            maxlength="100"
            [(ngModel)]="name"
            placeholder="Example Arcade"
        /></label>
        <label class="block"
          ><span class="label">Website <span class="text-fg-3 font-normal">(optional)</span></span
          ><input
            class="input"
            placeholder="example.org"
            name="url"
            appWebAddress
            #site="ngModel"
            [(ngModel)]="url"
            maxlength="1024" /><app-web-address-error [of]="site"
        /></label>
      </div>
      @if (ai.drafts() && (note() || !valid())) {
        <div class="flex flex-wrap items-center gap-x-3 gap-y-2">
          <button
            type="button"
            class="btn btn-secondary btn-sm"
            [disabled]="!url.trim() || site.invalid || reading()"
            (click)="read()"
          >
            {{ reading() ? 'Reading…' : 'Fill in from the website' }}
          </button>
          <span class="text-note flex-1 basis-60" role="status">{{
            note() ||
              'Sends the page’s text to ' +
                ai.recipient +
                ', which proposes what is still empty. Up to $' +
                ai.draftCost() +
                ' of this workspace’s usage.'
          }}</span>
        </div>
      }
      <label class="block"
        ><span class="label">Who is it for?</span
        ><input
          class="input"
          name="audience"
          placeholder="Independent game developers"
          required
          [(ngModel)]="audience"
          maxlength="500"
      /></label>
      <label class="block"
        ><span class="label">What problem does it solve?</span
        ><textarea
          rows="2"
          class="textarea"
          placeholder="Sharing a playable game without setting up hosting"
          name="problem"
          required
          [(ngModel)]="problem"
          maxlength="1000"
        ></textarea>
      </label>
      <label class="block"
        ><span class="label">What counts as success?</span
        ><input
          class="input"
          name="goal"
          placeholder="Publish a first game"
          required
          [(ngModel)]="goal"
          maxlength="300"
      /></label>
      <details [open]="!!(item()?.exclusions || item()?.rule || item()?.kit)">
        <summary class="text-sm cursor-pointer text-fg-2 hover:text-fg">
          {{ ai.drafts() ? 'Improve matches and drafts' : 'Exclude keywords' }}
        </summary>
        <div class="mt-3 grid gap-4">
          @if (matching && ai.drafts()) {
            <label class="block"
              ><span class="label">What makes a match good?</span
              ><textarea
                rows="2"
                class="textarea"
                name="rule"
                placeholder="Only people who ask for help with their own site. No articles or launches."
                [(ngModel)]="rule"
                maxlength="500"
              ></textarea>
              <span class="hint">AI follows this when it picks posts.</span>
            </label>
          }
          <label class="block"
            ><span class="label">Ignore results containing these phrases</span
            ><input
              class="input"
              name="exclusions"
              placeholder="board games, gambling"
              [(ngModel)]="exclusions"
              maxlength="500"
          /></label>
          @if (ai.drafts()) {
            <label class="block"
              ><span class="label">Facts for drafts</span
              ><textarea
                rows="3"
                class="textarea"
                name="kit"
                placeholder="Made by two former bookkeepers. 1,200 people use it. Free for up to five clients."
                [(ngModel)]="kit"
                maxlength="2000"
              ></textarea>
              <span class="hint"
                >Who you are, numbers, links and offers. AI may use them when it drafts a message,
                and leaves a gap for what it doesn’t know.</span
              >
            </label>
          }
        </div>
      </details>
      @if (matching) {
        <label class="flex items-start gap-2"
          ><input type="checkbox" class="checkbox mt-0.5" name="ai" [(ngModel)]="matched" /><span
            >Let AI pick the posts that fit<span class="hint block"
              >Sends this product’s name, audience, problem and what makes a match good, and posts
              from its feeds, pages and the directory with your last decisions, to
              {{ ai.recipient }}. About &#36;{{ price }} of this workspace’s usage for 1,000 posts.
              Without it, posts are matched by shared words.</span
            ></span
          ></label
        >
      }
      @if (error()) {
        <p class="field-error" role="alert">{{ error() }}</p>
      }
      <div class="flex flex-wrap items-center justify-end gap-2">
        @if (!first()) {
          <button type="button" class="btn btn-ghost" (click)="cancel()" [disabled]="saving()">
            Cancel
          </button>
        }
        <button
          type="submit"
          class="btn btn-primary btn-lg"
          [class.w-full]="first()"
          [disabled]="f.invalid || !valid() || saving()"
        >
          {{
            saving()
              ? 'Saving…'
              : item()
                ? 'Save changes'
                : first()
                  ? 'Continue to sources'
                  : 'Add product'
          }}
        </button>
      </div>
    </form>
  `,
})
export class ProductForm implements OnInit {
  readonly item = input<Product>();
  readonly first = input(false);
  readonly saved = output<Product>();
  readonly cancelled = output();
  readonly p = inject(Portfolio);
  readonly saving = signal(false);
  readonly error = signal('');
  private readonly form = viewChild(NgForm);
  private readonly unsaved = trackUnsavedChanges(() => !!this.form()?.dirty);
  private revision?: number;
  name = '';
  url = '';
  audience = '';
  problem = '';
  goal = '';
  exclusions = '';
  rule = '';
  kit = '';
  matched = true;
  readonly ai = inject(Ai);
  readonly reading = signal(false);
  readonly note = signal('');
  readonly matching = inject(CONFIG).settings.ai.matching;
  readonly price = dollars(this.matching?.thousandPostsUsd ?? 0);
  ngOnInit() {
    const v = this.item();
    if (!v) return;
    this.revision = v.revision;
    this.name = v.name;
    this.url = v.url ?? '';
    this.audience = v.audience;
    this.problem = v.problem;
    this.goal = v.goal;
    this.exclusions = v.exclusions ?? '';
    this.rule = v.rule;
    this.kit = v.kit;
    this.matched = !v.wordsOnly;
  }
  valid() {
    return [this.name, this.audience, this.goal, this.problem].every((s) => s.trim());
  }
  /** Proposes what is still empty from the product's website. What the person wrote stays. */
  async read() {
    if (this.reading()) return;
    this.reading.set(true);
    try {
      const body = { url: this.url.trim(), model: this.ai.requested() };
      const found = await this.p.post<Profile>('/products/draft', body);
      if (body.url !== this.url.trim()) {
        this.note.set('The website changed. Try again to fill in from the new address.');
        return;
      }
      for (const key of ['name', 'audience', 'problem', 'goal'] as const)
        this[key] = this[key].trim() || found[key];
      this.form()?.form.markAsDirty();
      this.note.set('Check what AI wrote. It decides what Xygnal finds.');
    } catch {
      /* The error interceptor shows it. */
    } finally {
      this.reading.set(false);
    }
  }
  async cancel() {
    if (await this.unsaved.confirmLeave()) this.cancelled.emit();
  }
  async submit() {
    if (this.saving() || !this.valid()) return;
    this.error.set('');
    this.saving.set(true);
    const prev = this.item();
    const body = {
      name: this.name.trim(),
      url: this.url.trim() || null,
      audience: this.audience.trim(),
      problem: this.problem.trim(),
      goal: this.goal.trim(),
      exclusions: this.exclusions.trim(),
      rule: this.rule.trim(),
      kit: this.kit.trim(),
      wordsOnly: !this.matched,
      revision: this.revision,
    };
    try {
      const v = await (prev
        ? this.p.put<Product>('/products/' + prev.id, body, inlineErrors())
        : this.p.post<Product>('/products', body, inlineErrors()));
      this.form()?.form.markAsPristine();
      this.p.products.update((ps) => [...ps.filter((row) => row.id !== v.id), v]);
      this.saved.emit(v);
    } catch (error) {
      const latest = async () =>
        (await this.p.all<Product>('/products')).find((row) => row.id === prev!.id)!;
      const rebase = (row: Product) => (this.revision = row.revision);
      this.error.set(await saveError(error, prev && { revision: this.revision!, latest, rebase }));
    } finally {
      this.saving.set(false);
    }
  }
}
