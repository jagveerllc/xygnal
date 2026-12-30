import {
  Component,
  computed,
  inject,
  input,
  OnInit,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule, NgForm } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { inlineErrors } from '@jagveerllc/platform/http';
import { ModelSelect } from '@jagveerllc/platform/shell';
import { LoadErrorComponent, trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { Ai } from '@/core/ai';
import { load } from '@/core/load';
import { saveError } from '@/core/save-error';
import { Portfolio } from '@/portfolio';
import { PanelFocusDirective } from '@/shared/panel-focus.directive';
import { WebAddressDirective } from '@/shared/web-address.directive';
import { Detail } from '../discovery/discovery';
import { Action, dateInput, Draft, Grant, names } from './types';

interface Contact {
  id: string;
  name: string;
  email: string;
  consent: boolean;
}

/** A new draft, filled from the link that opened it, or changes to an existing one. */
@Component({
  selector: 'app-action-editor',
  imports: [
    FormsModule,
    LoadErrorComponent,
    ModelSelect,
    PanelFocusDirective,
    RouterLink,
    WebAddressDirective,
  ],
  templateUrl: './action-editor.html',
})
export class ActionEditor implements OnInit {
  readonly p = inject(Portfolio);
  private readonly params = toSignal(inject(ActivatedRoute).queryParamMap, { requireSync: true });
  private readonly form = viewChild(NgForm);
  readonly action = input<Action>();
  readonly saved = output<Action>();
  readonly closed = output();
  readonly names = names;
  readonly channels = Object.keys(names).filter((c) => c !== 'resend');

  readonly busy = signal(false);
  readonly error = signal('');
  /** What the action says now, when someone else changed it while this form was open. */
  readonly theirs = signal<Action | null>(null);
  readonly product = signal('');
  readonly grant = signal('');
  draft!: Draft;
  private prefilledBody?: string;
  due = '';

  readonly ai = inject(Ai);
  readonly writing = signal(false);
  /** An answer that arrived after the person started editing the text. */
  readonly suggestion = signal<string | null>(null);
  /** The text that an AI draft replaced. */
  readonly replaced = signal<string | null>(null);
  note = '';

  /** The link chose the product, so it can't be changed here. */
  readonly fixed = computed(
    () =>
      !!this.action() ||
      !!this.p.productId() ||
      this.params().has('opportunityId') ||
      !!this.contactId()
  );
  readonly contactId = computed(() => (this.action() ? null : this.params().get('contactId')));
  readonly opportunity = signal<Detail | null>(null);

  readonly choices = load(async () => {
    const productId = this.product();
    if (!productId) return { campaigns: [], accounts: [], contacts: [] };
    const [campaigns, connections] = await Promise.all([
      this.p.all<{ id: string; name: string }>('/campaigns', { productId }),
      this.p.all<Grant>('/connections'),
    ]);
    const accounts = connections.filter((g) => g.productId === productId && g.canPublish);
    const contacts = accounts.some((g) => g.channel === 'resend')
      ? await this.p.all<Contact>('/contacts', { productId })
      : [];
    if (this.contactId() && !this.grant()) {
      const account = accounts.find((g) => g.channel === 'resend');
      if (account) this.setAccount(account.id, account.channel);
    }
    return { campaigns, accounts, contacts: contacts.filter((c) => c.consent) };
  });
  readonly accounts = computed(() => this.choices.result()?.accounts ?? []);
  readonly account = computed(() => this.accounts().find((g) => g.id === this.grant()));
  private readonly unsaved = trackUnsavedChanges(() => !!this.form()?.dirty);

  ngOnInit() {
    const action = this.action();
    const query = this.params();
    this.draft = action
      ? { ...action }
      : {
          productId: this.p.productId() ?? this.p.products()[0].id,
          title: query.get('title') ?? '',
          channel: this.contactId() ? 'resend' : 'manual',
          ownerId: this.p.team.me(),
          cost: 0,
          currency: 'USD',
          campaignId: query.get('campaignId'),
          contactId: this.contactId(),
          opportunityId: query.get('opportunityId'),
        };
    const days = Number(query.get('days'));
    const later = days ? new Date(Date.now() + days * 86_400_000) : null;
    const due = action?.dueAt ? new Date(action.dueAt) : later;
    this.due = due ? dateInput(due) : '';
    this.grant.set(action?.connectionId ?? '');
    this.product.set(this.draft.productId);
    if (this.draft.opportunityId) void this.begin(this.draft.opportunityId, !action);
  }

  /** A new draft starts with what the opportunity says. */
  private async begin(id: string, fresh: boolean) {
    const found = await this.p.get<Detail>('/opportunities/' + id).catch(() => null);
    if (found && fresh && !this.form()?.dirty) {
      this.draft.title ||= found.title.slice(0, 160);
      this.draft.destination ??= found.url;
      const notes = found.history.filter(
        (h) => h.reason && ['qualify', 'verify', 'assign'].includes(h.decision)
      );
      if (this.draft.body == null) {
        this.prefilledBody = notes.map((h) => h.reason).join('\n');
        this.draft.body = this.prefilledBody;
      }
      if (found.deadline && !found.progress) this.due ||= found.deadline + 'T12:00';
    }
    this.opportunity.set(found);
  }

  /** Writes a first version from the opportunity and the product's profile. */
  async write(opportunityId: string) {
    if (this.writing()) return;
    this.writing.set(true);
    try {
      const before = this.draft.body;
      const body = { note: this.note.trim(), model: this.ai.requested() };
      const { text } = await this.p.post<{ text: string }>(
        `/opportunities/${opportunityId}/draft`,
        body
      );
      // History can arrive during drafting. Keep those initial notes available
      // through Undo without treating them as an edit by the person.
      const initialized = before == null && this.draft.body === this.prefilledBody;
      if (this.draft.body === before || initialized) this.useDraft(text);
      else this.suggestion.set(text);
    } catch {
      /* The error interceptor shows it. */
    } finally {
      this.writing.set(false);
    }
  }

  useDraft(text: string) {
    this.suggestion.set(null);
    this.replaced.set(this.draft.body ?? '');
    this.draft.body = text;
    this.form()?.form.markAsDirty();
  }

  /** What the product's settings say for drafts, to shorten by hand. */
  readonly facts = computed(() => this.p.products().find((p) => p.id === this.product())?.kit);

  addFacts() {
    this.draft.body = [this.draft.body?.trim(), this.facts()].filter(Boolean).join('\n\n');
    this.form()?.form.markAsDirty();
  }

  undo() {
    this.draft.body = this.replaced()!;
    this.replaced.set(null);
  }

  changeProduct(id: string) {
    this.draft.productId = id;
    this.draft.campaignId = null;
    if (this.grant()) this.setAccount('');
    this.product.set(id);
  }

  /** Another account has another audience. What only fits the old channel goes. */
  setAccount(id: string, channel = this.accounts().find((g) => g.id === id)?.channel) {
    let audience: string | undefined;
    if (channel === 'resend') audience = 'recipient';
    else if (channel && channel !== 'caxadia') audience = 'public';
    this.grant.set(id);
    Object.assign(this.draft, {
      connectionId: id || null,
      channel: channel ?? 'manual',
      audience,
      contactId: channel === 'resend' ? this.draft.contactId : null,
      replyToId: null,
      subject: undefined,
      destination: undefined,
      altText: undefined,
      imageBase64: undefined,
    });
  }

  upload(input: HTMLInputElement) {
    const file = input.files?.[0];
    this.draft.imageBase64 = undefined;
    if (!file) return;
    if (file.type !== 'image/jpeg' || file.size > 4 * 1024 * 1024) {
      this.error.set('Choose a JPEG of at most 4 MiB.');
      input.value = '';
      return;
    }
    const reader = new FileReader();
    this.busy.set(true);
    reader.onload = () => {
      this.draft.imageBase64 = String(reader.result).split(',')[1];
      this.error.set('');
    };
    reader.onerror = () => this.error.set('The image could not be read.');
    reader.onloadend = () => this.busy.set(false);
    reader.readAsDataURL(file);
  }

  async cancel() {
    if (await this.unsaved.confirmLeave()) {
      this.form()?.form.markAsPristine();
      this.closed.emit();
    }
  }

  async save() {
    if (this.busy()) return;
    const id = this.action()?.id;
    this.busy.set(true);
    this.error.set('');
    this.theirs.set(null);
    try {
      const body = {
        ...this.draft,
        dueAt: this.due ? new Date(this.due).toISOString() : null,
        replyToId: this.draft.replyToId || null,
        campaignId: this.draft.campaignId || null,
        cost: this.draft.cost || 0,
      };
      const action = id
        ? await this.p.put<Action>('/actions/' + id, body, inlineErrors())
        : await this.p.post<Action>('/actions', body, inlineErrors());
      this.form()?.form.markAsPristine();
      this.saved.emit(action);
    } catch (error) {
      this.error.set(
        await saveError(
          error,
          id
            ? {
                revision: this.draft.revision!,
                latest: () => this.p.get<Action>('/actions/' + id),
                rebase: (latest) => {
                  this.draft.revision = latest.revision;
                  this.theirs.set(latest);
                },
              }
            : undefined
        )
      );
    } finally {
      this.busy.set(false);
    }
  }
}
