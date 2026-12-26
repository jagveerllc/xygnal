import { Component, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { TitleCasePipe } from '@angular/common';
import { FormsModule, NgForm } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { inlineErrors, isNotFound } from '@jagveerllc/platform/http';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { LoadMore } from '@jagveerllc/platform/lists';
import { PageTitle } from '@jagveerllc/platform/shell';
import {
  ConfirmService,
  initial,
  LoadErrorComponent,
  ToastService,
  trackUnsavedChanges,
} from '@jagveerllc/platform/ui';
import { load } from '@/core/load';
import { saveError } from '@/core/save-error';
import { Portfolio } from '@/portfolio';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';
import { dateInput, labels } from '../actions/types';
import { ContactFile } from './contact-file';

interface Contact {
  id: string;
  productId: string;
  name: string;
  email: string;
  source: string;
  stage: string;
  ownerId: string | null;
  /** The match through which they met. */
  opportunityId: string | null;
  followUpAt: string | null;
  consent: boolean;
  revision: number;
}
interface Journey {
  contact: Contact;
  history: { at: string; kind: string; detail: string }[];
  /** That match's title, while it is shown. */
  match: string | null;
  actions: { id: string; title: string; status: string; dueAt: string | null }[];
}

/** The people of a product. `?contactId=` opens one and `?new=true` adds one, so both have a link and a way back. */
@Component({
  selector: 'app-contacts',
  imports: [
    ContactFile,
    FormsModule,
    LoadErrorComponent,
    LoadMore,
    PanelFocusDirective,
    RegionDatePipe,
    RouterLink,
    TitleCasePipe,
  ],
  templateUrl: './contacts.page.html',
})
export class ContactsPage {
  readonly p = inject(Portfolio);
  private readonly router = inject(Router);
  private readonly query = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  private readonly toast = inject(ToastService);
  private readonly confirm = inject(ConfirmService);
  private readonly titles = inject(PageTitle);
  readonly initial = initial;
  readonly labels = labels;
  readonly admin = this.p.workspace.canManage;
  readonly products = computed(() => this.p.products().filter((p) => !p.isSample));
  readonly stages = ['interested', 'evaluating', 'activated', 'closed'];
  readonly q = computed(() => (this.query().get('q') ?? '').slice(0, 150));
  search = '';
  readonly contacts = this.p.pages<Contact>(
    () => (this.admin() ? ['/contacts', { productId: this.p.productId(), q: this.q() }] : null),
    ['contact', 'contacts']
  );
  readonly contactId = computed(() => (this.admin() ? this.query().get('contactId') : null));
  readonly journey = load(async () => {
    const id = this.contactId();
    return id ? this.p.get<Journey>('/contacts/' + encodeURIComponent(id)) : null;
  });
  readonly missing = computed(() => isNotFound(this.journey.error()));
  readonly edit = signal(false);
  readonly importing = signal(false);
  /** The opt-in or opt-out form is open. */
  readonly permission = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  private readonly form = viewChild<NgForm>('editor');
  private readonly unsaved = trackUnsavedChanges(() => !!this.form()?.dirty || !!this.note.trim());
  draft = this.blank();
  private revision = 0;
  proof = '';
  note = '';

  constructor() {
    effect(() => {
      this.search = this.q();
      const fresh = this.query().get('new') === 'true' && this.admin();
      untracked(() => (fresh ? this.start() : this.reset()));
    });
    effect(() => {
      this.titles.set(this.journey.result()?.contact.name ?? 'Contacts');
    });
  }

  private blank() {
    const query = this.query();
    return {
      productId: this.p.productId() ?? this.products()[0]?.id ?? '',
      name: '',
      email: '',
      source: (query.get('source') ?? '').slice(0, 300),
      stage: 'interested',
      ownerId: this.p.team.me(),
      opportunityId: query.get('opportunityId'),
      followUpAt: '',
      consent: false,
    };
  }

  private reset() {
    this.edit.set(false);
    this.importing.set(false);
    this.permission.set(false);
    this.error.set('');
    this.proof = this.note = '';
  }

  go(contactId?: string, replaceUrl = false) {
    return this.router.navigate(this.p.link('contacts'), {
      queryParams: { productId: this.p.productId(), q: this.search.trim() || null, contactId },
      replaceUrl,
    });
  }

  resetConsent() {
    this.draft.consent = false;
    this.proof = '';
  }

  start(record?: Contact) {
    this.reset();
    this.revision = record?.revision ?? 0;
    this.draft = record
      ? { ...record, followUpAt: record.followUpAt ? dateInput(new Date(record.followUpAt)) : '' }
      : this.blank();
    this.edit.set(true);
  }

  async cancel() {
    if (!(await this.unsaved.confirmLeave())) return;
    // Leaving the page would ask again.
    this.form()?.form.markAsPristine();
    this.note = '';
    this.edit.set(false);
    if (!this.contactId()) await this.go(undefined, true);
  }

  save() {
    const id = this.contactId();
    const followUpAt = this.draft.followUpAt ? new Date(this.draft.followUpAt).toISOString() : null;
    const input = { ...this.draft, followUpAt, proof: this.proof, revision: this.revision };
    return this.change(this.revision, () =>
      id
        ? this.p.put<Contact>('/contacts/' + id, input, inlineErrors())
        : this.p.post<Contact>('/contacts', input, inlineErrors())
    );
  }

  consent(c: Contact) {
    const input = { consent: !c.consent, revision: c.revision, proof: this.proof };
    return this.change(c.revision, () =>
      this.p.post<Contact>('/contacts/' + c.id + '/consent', input, inlineErrors())
    );
  }

  log(c: Contact) {
    const input = { revision: c.revision, detail: this.note };
    return this.change(c.revision, () =>
      this.p.post<Contact>('/contacts/' + c.id + '/touchpoints', input, inlineErrors())
    );
  }

  private async change(revision: number, write: () => Promise<Contact>) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const { id } = await write();
      this.form()?.form.markAsPristine();
      this.reset();
      this.toast.success('Contact saved.');
      this.contacts.refresh();
      if (this.contactId() === id) this.journey.refresh();
      else await this.go(id, true);
    } catch (error) {
      const id = this.contactId();
      const latest = async () => (await this.p.get<Journey>('/contacts/' + id)).contact;
      const rebase = (contact: Contact) => {
        this.revision = contact.revision;
        this.journey.refresh();
      };
      this.error.set(await saveError(error, id ? { revision, latest, rebase } : undefined));
    } finally {
      this.busy.set(false);
    }
  }

  async erase(c: Contact) {
    const sure = await this.confirm.ask({
      title: 'Erase this contact?',
      message:
        'This removes contact details, history and linked message content. Existing opt-outs still apply.',
      confirmLabel: 'Erase contact',
    });
    if (!sure || this.busy()) return;
    this.busy.set(true);
    try {
      await this.p.delete('/contacts/' + c.id + '?revision=' + c.revision);
      this.note = '';
      this.toast.success('Contact erased.');
      this.contacts.refresh();
      await this.go(undefined, true);
    } catch {
      this.journey.refresh();
    } finally {
      this.busy.set(false);
    }
  }

  exportJourney(journey: Journey) {
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(journey, null, 2)], { type: 'application/json' })
    );
    const a = document.createElement('a');
    a.href = url;
    a.download = 'contact-journey.json';
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
}
