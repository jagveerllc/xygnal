import { computed, effect, inject, Injectable, signal, untracked } from '@angular/core';
import { HttpClient, HttpContext } from '@angular/common/http';
import { ActivatedRoute, Router } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { inlineErrors } from '@jagveerllc/platform/http';
import { type Page, pagedList } from '@jagveerllc/platform/lists';
import { Workspaces } from '@jagveerllc/platform/shell';
import { Member, Team } from '@/core/team';

export interface Product {
  id: string;
  name: string;
  url: string;
  audience: string;
  problem: string;
  exclusions: string;
  goal: string;
  /** What a good match is, for the AI model that picks posts. */
  rule: string;
  /** Facts for messages that AI drafts. */
  kit: string;
  isSample: boolean;
  revision: number;
  /** Its posts are matched by words, without the AI model. */
  wordsOnly: boolean;
  /** The problem code that keeps the AI model from matching now. */
  matchProblem?: string;
}

type Params = Record<string, string | number | boolean | undefined | null>;

/** Provided inside one workspace only. An old request can never target a newly selected team. */
@Injectable()
export class Portfolio {
  readonly workspace = inject(Workspaces);
  readonly slug = this.workspace.current()!.slug;
  readonly base = () => '/api/workspaces/' + encodeURIComponent(this.slug);
  readonly link = (path: string) => ['/w', this.slug, ...path.split('/')];
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly params = toSignal(this.route.queryParamMap, { requireSync: true });
  readonly products = signal<Product[]>([]);
  name(id: string) {
    const p = this.products().find((item) => item.id === id);
    return p ? p.name + (p.isSample ? ' · Sample' : '') : 'Product';
  }
  readonly product = computed(
    () => this.products().find((p) => p.id === this.params().get('productId')) ?? null
  );
  readonly productId = computed(() => this.product()?.id ?? null);
  readonly team = new Team();
  readonly pending = signal(true);
  readonly failed = signal(false);
  private version = 0;

  async reload() {
    const version = ++this.version;
    this.failed.set(false);
    try {
      const [products, members] = await Promise.all([
        this.all<Product>('/products'),
        this.get<Member[]>('/members'),
      ]);
      if (version !== this.version) return;
      this.products.set(products);
      this.team.members.set(members);
    } catch {
      if (version === this.version) this.failed.set(true);
    } finally {
      if (version === this.version) this.pending.set(false);
    }
  }
  /** Another product on the same page. The tab and the filters stay; an open record belongs to the old product. */
  select(id: string) {
    const { tab, q, status, kind } = this.route.snapshot.queryParams;
    return this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { productId: id || null, tab, q, status, kind },
    });
  }
  /** Reads fail quietly: the page that asked says so and offers a retry. */
  get<T>(path: string, params: Params = {}) {
    const query: Record<string, string | number | boolean> = {};
    for (const [key, value] of Object.entries(params)) {
      if (value != null && value !== '') query[key] = value;
    }
    return firstValueFrom(
      this.http.get<T>(this.base() + path, { params: query, ...inlineErrors() })
    );
  }
  /** Every item of a list, for a choice or a sum that needs them all. */
  async all<T>(path: string, params: Params = {}): Promise<T[]> {
    const items: T[] = [];
    let cursor: string | null | undefined;
    do {
      const page: Page<T> = await this.get(path, { ...params, cursor, limit: 100 });
      items.push(...page.items);
      cursor = page.nextCursor;
    } while (cursor);
    return items;
  }
  /**
   * A list with "Load more", for the page being created. It starts over when a signal that `request` reads changes, and
   * is empty while there is nothing to ask. `refresh()` reads what is shown again without losing the reader's place.
   */
  pages<T>(
    request: () => readonly [path: string, params?: Params] | null,
    noun: readonly [one: string, many: string]
  ) {
    const asked = computed(request);
    const list = pagedList<T>({
      fetch: (cursor) => {
        const [path, params] = asked()!;
        return this.get<Page<T>>(path, { ...params, cursor });
      },
      noun,
    });
    effect(() => {
      const ready = !!asked();
      untracked(() => (ready ? void list.load() : list.clear()));
    });
    return Object.assign(list, {
      refresh: () => list.load({ keep: true, pages: Math.max(1, list.pages) }),
    });
  }
  /** A failed write is a toast. A form that shows the failure itself passes `inlineErrors()`. */
  post<T>(path: string, body: unknown = {}, options: { context?: HttpContext } = {}) {
    return firstValueFrom(this.http.post<T>(this.base() + path, body, options));
  }
  put<T>(path: string, body: unknown, options: { context?: HttpContext } = {}) {
    return firstValueFrom(this.http.put<T>(this.base() + path, body, options));
  }
  delete<T = void>(path: string, options: { context?: HttpContext } = {}) {
    return firstValueFrom(this.http.delete<T>(this.base() + path, options));
  }
}
