import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { inlineErrors, isNotFound } from '@jagveerllc/platform/http';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { PageTitle } from '@jagveerllc/platform/shell';
import { ConfirmService, LoadErrorComponent, trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { firstValueFrom } from 'rxjs';
import { load } from '@/core/load';
import { saveError } from '@/core/save-error';
import { Portfolio } from '@/portfolio';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';
import { Results } from '../growth/results';
import { timeText } from '../growth/types';
import { ActionApproval } from './action-approval';
import { Action, isOpen, labels, names, Preview } from './types';

interface Change {
  revision: number;
  title: string;
  body: string;
  status: string;
  at: string;
}

/** One action: what it says, where it stands and the next step. */
@Component({
  selector: 'app-action-detail',
  imports: [
    ActionApproval,
    FormsModule,
    LoadErrorComponent,
    PanelFocusDirective,
    RegionDatePipe,
    Results,
    RouterLink,
  ],
  templateUrl: './action-detail.html',
})
export class ActionDetail {
  readonly p = inject(Portfolio);
  private readonly http = inject(HttpClient);
  private readonly confirm = inject(ConfirmService);
  private readonly titles = inject(PageTitle);
  readonly id = input.required<string>();
  readonly edit = output<Action>();
  readonly changed = output();
  readonly closed = output();
  readonly names = names;
  readonly labels = labels;
  readonly isOpen = isOpen;

  private readonly path = computed(() => '/actions/' + encodeURIComponent(this.id()));
  readonly action = load(() => this.p.get<Action>(this.path()));
  readonly missing = computed(() => isNotFound(this.action.error()));
  readonly canChange = computed(() => {
    const action = this.action.result();
    const { canEdit, canManage } = this.p.workspace;
    return !!action && canEdit() && (!action.connectionId || canManage());
  });
  /** Nobody else reviews what a person does in their own workspace, so one step is enough there. */
  readonly finishable = computed(() => {
    const action = this.action.result();
    const steps =
      this.p.workspace.current()?.kind === 'Personal' ? ['draft', 'review', 'ready'] : ['ready'];
    return !!action && !action.connectionId && steps.includes(action.status);
  });
  readonly busy = signal(false);
  readonly error = signal('');
  readonly evidence = signal('');
  readonly minutes = signal<number | null>(null);
  readonly time = timeText;
  readonly preview = signal<Preview | null>(null);
  readonly photo = signal('');
  readonly showing = signal<'history' | 'replies' | null>(null);
  readonly history = load(async () =>
    this.showing() === 'history' ? this.p.get<Change[]>(this.path() + '/history') : []
  );
  readonly replies = load(async () =>
    this.showing() === 'replies'
      ? this.p.get<{ id: string; body: string }[]>(this.path() + '/replies')
      : []
  );
  /** Only another image is worth another download, not every change of the action. */
  private readonly image = computed(() => this.action.result()?.imageDigest);

  constructor() {
    trackUnsavedChanges(() => !!(this.evidence().trim() || this.minutes()));
    effect(() => {
      const title = this.action.result()?.title;
      if (title) this.titles.set(title);
    });
    effect((cleanup) => {
      if (!this.image()) return;
      const url = this.p.base() + this.path() + '/image';
      let address = '';
      let active = true;
      cleanup(() => {
        active = false;
        this.photo.set('');
        if (address) URL.revokeObjectURL(address);
      });
      firstValueFrom(this.http.get(url, { responseType: 'blob', ...inlineErrors() })).then(
        (blob) => {
          if (active) this.photo.set((address = URL.createObjectURL(blob)));
        },
        () => {
          if (active) this.error.set('Couldn’t load the image. Reload the page to approve it.');
        }
      );
    });
  }

  async cancel(action: Action) {
    const sure = await this.confirm.ask({
      title: 'Cancel this action?',
      message: 'It moves to the closed actions, and a queued message is not sent.',
      confirmLabel: 'Yes, cancel action',
      cancelLabel: 'Keep action',
    });
    if (sure) await this.decide(action, 'cancel');
  }

  async decide(action: Action, step: string) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const body = {
        revision: action.revision,
        evidence: this.evidence(),
        minutes: this.minutes() ?? 0,
        previewToken: this.preview()?.previewToken,
      };
      const result = await this.p.post<Preview | Action>(
        this.path() + '/' + step,
        body,
        inlineErrors()
      );
      if ('previewToken' in result) this.preview.set(result);
      else {
        this.preview.set(null);
        this.evidence.set('');
        this.minutes.set(null);
        this.action.set(result);
        this.changed.emit();
      }
    } catch (error) {
      // A new preview has to show what changed, also when the first one was fine.
      this.preview.set(null);
      this.error.set(
        await saveError(error, {
          revision: action.revision,
          latest: () => this.p.get<Action>(this.path()),
          rebase: (latest) => this.action.set(latest),
          changed: 'Someone else changed this action. Read what it says now before you go on.',
        })
      );
    } finally {
      this.busy.set(false);
    }
  }
}
