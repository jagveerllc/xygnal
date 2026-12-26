import {
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Portfolio } from '@/portfolio';
import { load } from '@/core/load';
import { saveError } from '@/core/save-error';
import { inlineErrors } from '@jagveerllc/platform/http';
import { formatDate, RegionDatePipe } from '@jagveerllc/platform/i18n';
import { Page } from '@jagveerllc/platform/lists';
import { PageTitle } from '@jagveerllc/platform/shell';
import {
  ConfirmService,
  LoadErrorComponent,
  MenuKeysDirective,
  ToastService,
  trackUnsavedChanges,
} from '@jagveerllc/platform/ui';
import { WebAddressDirective, WebAddressError } from '@/shared/web-address.directive';
import { Action, isOpen, labels as workLabels } from '../actions/types';
import { Results } from '../growth/results';
import { Detail, kindOf, Opportunity } from './discovery';

type Decision =
  'qualify' | 'reopen' | 'assign' | 'snooze' | 'close' | 'dismiss' | 'verify' | 'merge';
interface Revision {
  title: string;
  text: string;
  observedAt: string;
  url?: string;
  deadline?: string;
}
@Component({
  selector: 'app-review',
  imports: [
    FormsModule,
    LoadErrorComponent,
    MenuKeysDirective,
    RegionDatePipe,
    Results,
    RouterLink,
    WebAddressDirective,
    WebAddressError,
  ],
  templateUrl: './review.html',
})
export class Review {
  readonly p = inject(Portfolio);
  readonly kindOf = kindOf;
  private readonly confirm = inject(ConfirmService);
  readonly id = input.required<string>();
  readonly reviewed = output<string>();
  readonly closed = output();
  readonly detail = load(() =>
    this.p.get<Detail>('/opportunities/' + encodeURIComponent(this.id()))
  );
  readonly work = load(() => this.p.all<Action>('/actions', { opportunityId: this.id() }));
  /** Who they met here. Only admins see contacts. */
  readonly people = load(async () => {
    const opportunityId = this.id();
    return this.p.workspace.canManage()
      ? this.p.all<{ id: string; name: string; stage: string }>('/contacts', { opportunityId })
      : [];
  });
  readonly workLabels = workLabels;
  /** Only a real product has contacts. */
  readonly contacts = computed(() => {
    const productId = this.detail.result()?.productId;
    const product = this.p.products().find((p) => p.id === productId);
    return this.p.workspace.canManage() && !!product && !product.isSample;
  });
  /** What a result can be recorded for. */
  readonly finished = computed(
    () => this.work.result()?.filter((a) => !isOpen(a) && a.status !== 'canceled') ?? []
  );
  /** It may come again: a call or an event with a date, or something that was missed. */
  readonly yearly = computed(() => {
    const v = this.detail.result();
    return !!v?.deadline && (!!v.kind || v.progress === 'missed') && this.reminded() !== v.id;
  });
  private readonly reminded = signal('');
  private readonly toast = inject(ToastService);
  readonly menu = signal(false);
  readonly decision = signal<Decision | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly form = viewChild(NgForm);
  private readonly titles = inject(PageTitle);
  readonly targets = load(async () => {
    if (this.decision() !== 'merge') return null;
    const { items, nextCursor } = await this.p.get<Page<Opportunity>>('/opportunities', {
      productId: this.detail.result()?.productId,
      limit: 100,
    });
    return { items: items.filter((x) => x.id !== this.id()), more: !!nextCursor };
  });
  /** What people decide most is a button, the rest is in a menu. */
  readonly actions = computed<{ near: Decision[]; more: Decision[] }>(() => {
    const { status, progress } = this.detail.result() ?? {};
    if (status === 'closed' || status === 'dismissed') return { near: ['reopen'], more: [] };
    let near: Decision[] = ['snooze', 'dismiss'];
    if (progress === 'done') near = ['close'];
    else if (progress === 'missed') near = ['close', 'verify'];
    else if (status === 'snoozed') near = ['reopen', 'dismiss'];
    const all: Decision[] = ['verify', 'assign', 'snooze', 'dismiss', 'close', 'merge'];
    const more = all.filter((d) => !near.includes(d) && !(d === 'assign' && this.p.team.alone()));
    return { near, more };
  });
  readonly labels: Record<Decision, string> = {
    qualify: 'Qualify',
    reopen: 'Reopen',
    assign: 'Assign',
    snooze: 'Snooze',
    close: 'Close',
    dismiss: 'Dismiss',
    verify: 'Verify details',
    merge: 'Merge',
  };
  readonly historyId = signal('');
  readonly revisions = load(async () =>
    this.historyId() ? this.p.get<Revision[]>('/signals/' + this.historyId() + '/revisions') : []
  );
  reason = '';
  ownerId: string | null = null;
  snoozeUntil = '';
  deadline = '';
  url = '';
  timeZone = '';
  targetId = '';
  constructor() {
    trackUnsavedChanges(() => !!this.form()?.dirty);
    effect(() => {
      const title = this.detail.result()?.title;
      if (title) this.titles.set(title);
    });
  }
  begin(decision: Decision) {
    this.error.set('');
    this.menu.set(false);
    if (this.decision() === decision) {
      this.decision.set(null);
      return;
    }
    const v = this.detail.result();
    if (!v) return;
    this.reason = '';
    this.ownerId = v.ownerId ?? this.p.team.me();
    this.deadline = v.deadline ?? '';
    this.url = v.url ?? '';
    this.timeZone = v.timeZone ?? Intl.DateTimeFormat().resolvedOptions().timeZone;
    this.targetId = '';
    this.snoozeUntil = '';
    this.decision.set(decision);
  }
  /** An action for next year, 90 days before the same date. It has no link to this match, which expires. */
  async remind(v: Detail) {
    if (this.busy()) return;
    const due = new Date(v.deadline + 'T09:00');
    due.setFullYear(due.getFullYear() + 1);
    due.setDate(due.getDate() - 90);
    this.busy.set(true);
    try {
      await this.p.post('/actions', {
        productId: v.productId,
        title: ('Check the next dates of ' + v.title).slice(0, 160),
        body: `The last deadline was ${v.deadline}.`,
        destination: v.url,
        dueAt: due.toISOString(),
        ownerId: this.p.team.me(),
      });
      this.reminded.set(v.id);
      this.toast.success(`It’s in your actions, due ${formatDate(due.toISOString())}.`);
    } catch {
      /* The error interceptor shows it. */
    } finally {
      this.busy.set(false);
    }
  }
  async submit(decision: Decision) {
    const v = this.detail.result();
    if (!v || this.busy()) return;
    if (
      decision === 'merge' &&
      !(await this.confirm.ask({
        title: 'Merge these opportunities?',
        message:
          'The selected opportunity will receive this evidence and history. Verify the deadline again after merging.',
        confirmLabel: 'Merge',
        destructive: false,
      }))
    )
      return;
    this.busy.set(true);
    this.error.set('');
    const path = '/opportunities/' + v.id;
    const payload = {
      revision: v.revision,
      decision,
      reason: this.decision() === decision ? this.reason.trim() || null : null,
      ownerId: decision === 'assign' ? this.ownerId : null,
      snoozeUntil: decision === 'snooze' ? new Date(this.snoozeUntil).toISOString() : null,
      ...(decision === 'verify'
        ? { url: this.url.trim(), deadline: this.deadline || null, timeZone: this.timeZone.trim() }
        : {}),
      targetId: decision === 'merge' ? this.targetId : null,
    };
    try {
      await this.p.post(path + '/review', payload, inlineErrors());
      this.form()?.form.markAsPristine();
      this.decision.set(null);
      this.detail.refresh();
      this.reviewed.emit(decision === 'merge' ? this.targetId : v.id);
    } catch (error) {
      this.error.set(
        await saveError(error, {
          revision: v.revision,
          latest: () => this.p.get<Detail>(path),
          rebase: (latest) => this.detail.set(latest),
        })
      );
    } finally {
      this.busy.set(false);
    }
  }
}
