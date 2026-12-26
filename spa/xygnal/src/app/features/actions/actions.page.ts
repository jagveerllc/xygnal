import { Component, computed, effect, inject, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { PageTitle } from '@jagveerllc/platform/shell';
import { Portfolio } from '@/portfolio';
import { ActionDetail } from './action-detail';
import { ActionEditor } from './action-editor';
import { ActionList } from './action-list';
import { CalendarLink } from './calendar-link';
import { Action } from './types';

/** The list of actions. `?actionId=` opens one and `?new=true` starts a draft, so both have a link and a way back. */
@Component({
  selector: 'app-actions-page',
  imports: [ActionDetail, ActionEditor, ActionList, CalendarLink, RouterLink],
  template: `
    <div class="page">
      <header class="page-header">
        <div>
          <h1 class="page-title">Actions</h1>
          <p class="page-subtitle">
            Prepare a response, choose who will handle it and record what happened.
          </p>
        </div>
        <div class="page-actions">
          <button
            type="button"
            class="btn btn-ghost"
            [attr.aria-expanded]="calendar()"
            (click)="calendar.set(!calendar())"
          >
            Calendar
          </button>
          <a
            class="btn btn-secondary"
            [routerLink]="p.link('settings/connections')"
            [queryParams]="{ productId: p.productId() }"
            >Connections</a
          >
          @if (canStart()) {
            <button type="button" class="btn btn-primary" (click)="go({ new: true })">
              New action
            </button>
          }
        </div>
      </header>
      @if (calendar()) {
        <app-calendar-link class="card block max-w-3xl mb-5" />
      }
      @if (drafting()) {
        <app-action-editor (saved)="open($event)" (closed)="go({})" />
      } @else if (editing(); as action) {
        <app-action-editor [action]="action" (saved)="saved()" (closed)="editing.set(null)" />
      } @else if (actionId(); as id) {
        <app-action-detail
          [id]="id"
          (edit)="editing.set($event)"
          (changed)="refresh()"
          (closed)="go({})"
        />
      }
      <div [hidden]="panel()">
        @if (opportunityId() || campaignId()) {
          <p class="text-note mb-4">
            Showing one {{ opportunityId() ? 'opportunity' : 'campaign' }}.
            <a
              class="link"
              [routerLink]="p.link('actions')"
              [queryParams]="{ productId: p.productId() }"
              >Clear filter</a
            >
          </p>
        }
        <app-action-list
          [opportunityId]="opportunityId()"
          [campaignId]="campaignId()"
          (opened)="go({ actionId: $event })"
        />
      </div>
    </div>
  `,
})
export class ActionsPage {
  readonly p = inject(Portfolio);
  private readonly router = inject(Router);
  private readonly params = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  readonly opportunityId = computed(() => this.params().get('opportunityId'));
  readonly campaignId = computed(() => this.params().get('campaignId'));
  readonly actionId = computed(() => this.params().get('actionId'));
  readonly drafting = computed(
    () =>
      this.params().get('new') === 'true' &&
      this.p.workspace.canEdit() &&
      this.p.products().length > 0
  );
  readonly editing = signal<Action | null>(null);
  readonly calendar = signal(false);
  readonly panel = computed(() => this.drafting() || !!this.editing() || !!this.actionId());
  readonly canStart = computed(
    () => this.p.workspace.canEdit() && this.p.products().length > 0 && !this.panel()
  );
  private readonly list = viewChild(ActionList);

  constructor() {
    const title = inject(PageTitle);
    // An open action names the page after itself.
    effect(() => {
      if (!this.actionId()) title.set('Actions');
    });
    effect(() => {
      this.params();
      this.editing.set(null);
    });
  }

  go(target: { actionId?: string; new?: boolean }, replaceUrl = false) {
    return this.router.navigate(this.p.link('actions'), {
      queryParams: {
        productId: this.p.productId(),
        opportunityId: this.opportunityId(),
        campaignId: this.campaignId(),
        ...target,
      },
      replaceUrl,
    });
  }
  /** Back from a new action goes to the list, not to the form that made it. */
  open(action: Action) {
    this.refresh();
    return this.go({ actionId: action.id }, true);
  }
  saved() {
    this.editing.set(null);
    this.refresh();
  }
  refresh() {
    void this.list()?.actions.refresh();
  }
}
