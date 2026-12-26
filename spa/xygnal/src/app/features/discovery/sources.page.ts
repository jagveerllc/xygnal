import { Component, computed, effect, inject, signal, viewChild } from '@angular/core';
import { ActivatedRoute, RouterLink, Router } from '@angular/router';
import { FormsModule, NgForm } from '@angular/forms';
import { Portfolio } from '@/portfolio';
import { toSignal } from '@angular/core/rxjs-interop';
import { load } from '@/core/load';
import { errorMessage, inlineErrors } from '@jagveerllc/platform/http';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import {
  ConfirmService,
  CopyField,
  LoadErrorComponent,
  ToastService,
  trackUnsavedChanges,
} from '@jagveerllc/platform/ui';
import { Source } from './discovery';
import { Feed, FindFeed } from './find-feed';
import { SignalFile } from './signal-file';
import { SignalForm } from './signal-form';
import { SourceEdit } from './source-edit';
import { WebAddressDirective, WebAddressError } from '@/shared/web-address.directive';

@Component({
  selector: 'app-sources-page',
  imports: [
    CopyField,
    FindFeed,
    FormsModule,
    LoadErrorComponent,
    RegionDatePipe,
    RouterLink,
    SignalFile,
    SignalForm,
    SourceEdit,
    WebAddressDirective,
    WebAddressError,
  ],
  templateUrl: './sources.html',
})
export class SourcesPage {
  readonly p = inject(Portfolio);
  private readonly router = inject(Router);
  private readonly confirm = inject(ConfirmService);
  private readonly toast = inject(ToastService);
  readonly params = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  readonly sources = load(() => this.p.all<Source>('/sources'));
  readonly visible = computed(() =>
    this.sources.result()?.filter((s) => !this.p.productId() || s.productId === this.p.productId())
  );
  readonly kind = signal('');
  readonly productId = signal('');
  readonly selected = computed(() => this.p.products().find((v) => v.id === this.productId()));
  readonly secret = signal<Source | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly editing = signal('');
  private readonly form = viewChild<NgForm>('f');
  private readonly finder = viewChild(FindFeed);
  readonly options = computed(() => [
    ...(this.p.workspace.canManage()
      ? [
          { id: 'directory', label: 'Starter directory' },
          ...(!this.selected()?.isSample
            ? [
                { id: 'feed', label: 'RSS or Atom feed' },
                { id: 'page', label: 'Monitor a page' },
                { id: 'feedback', label: 'Feedback webhook' },
              ]
            : []),
        ]
      : []),
    { id: 'manual', label: 'Manual signal' },
    { id: 'file', label: 'CSV or JSON' },
  ]);
  name = '';
  url = '';
  days = 90;
  authorized = false;
  allowExport = false;
  readonly interval = computed(
    () => this.p.workspace.current()?.entitlements.limits['source_interval_hours'] ?? null
  );
  constructor() {
    trackUnsavedChanges(() => !!this.form()?.dirty);
    effect(() => {
      this.productId.set(this.p.productId() ?? this.p.products()[0]?.id ?? '');
      this.kind.set(
        this.params().get('import') ?? (this.p.workspace.canManage() ? 'directory' : 'manual')
      );
    });
    effect(() => {
      if (!this.options().some((o) => o.id === this.kind())) this.kind.set(this.options()[0].id);
    });
    effect(() => {
      this.productId();
      this.kind();
      this.authorized = false;
      this.allowExport = false;
      this.secret.set(null);
      this.error.set('');
    });
  }
  choose(feed: Feed) {
    this.name = feed.title;
    this.url = feed.feed;
    this.form()?.form.markAsDirty();
    document.getElementById('source-url')?.focus();
  }
  async connect() {
    const kind = this.kind();
    const productId = this.productId();
    if (this.busy() || !productId) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const input = {
        kind,
        productId,
        name: this.name || null,
        url: this.url || null,
        retentionDays: this.days,
        authorized: this.authorized,
        allowExport: this.allowExport,
      };
      const result = await this.p.post<Source>('/sources', input, inlineErrors());
      this.form()?.form.markAsPristine();
      this.url = '';
      this.name = '';
      this.authorized = false;
      this.allowExport = false;
      this.sources.refresh();
      this.finder()?.suggestions.refresh();
      this.toast.success('Source connected.');
      if (result.secret) this.secret.set(result);
      if (kind === 'directory')
        void this.router.navigate(this.p.link('explore'), { queryParams: { productId } });
    } catch (error) {
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
  /** A feed or page refreshes by itself. A plan that allows it sooner than planned makes the button useful. */
  canRefresh(s: Source) {
    if (s.kind === 'directory') return ['ready', 'partial', 'failed'].includes(s.status);
    const hours = this.interval();
    return (
      ['feed', 'page'].includes(s.kind) &&
      s.status === 'ready' &&
      !!hours &&
      Date.parse(s.lastSuccessAt ?? '') + hours * 3_600_000 <= Date.now()
    );
  }
  edited() {
    this.editing.set('');
    this.sources.refresh();
  }
  imported(productId: string) {
    void this.router.navigate(this.p.link('explore'), {
      queryParams: { productId, tab: 'signals' },
    });
  }
  async update(s: Source, action: string) {
    if (this.busy()) return;
    if (
      action === 'delete' &&
      !(await this.confirm.ask({
        title: 'Remove source?',
        message:
          'This deletes its evidence. Decisions and drafts that depend on it may no longer be available.',
        confirmLabel: 'Remove source',
      }))
    )
      return;
    if (
      action === 'rotate' &&
      !(await this.confirm.ask({
        title: 'Replace signing secret?',
        message: 'Your feedback integration will need the new secret immediately.',
        confirmLabel: 'Replace',
      }))
    )
      return;
    this.busy.set(true);
    try {
      if (action === 'delete') {
        await this.p.delete('/sources/' + s.id + '?revision=' + s.revision);
        if (this.secret()?.id === s.id) this.secret.set(null);
      } else {
        const updated = await this.p.post<Source>('/sources/' + s.id + '/' + action, {
          revision: s.revision,
        });
        if (updated.secret) this.secret.set(updated);
      }
    } catch {
      /* Refresh stale revisions after conflicts too. */
    } finally {
      this.busy.set(false);
      this.sources.refresh();
    }
  }
  endpoint(s: Source) {
    return window.location.origin + '/api/feedback/' + this.p.workspace.current()?.id + '/' + s.id;
  }
}
