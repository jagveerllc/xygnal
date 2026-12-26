import { Component, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { errorMessage, inlineErrors } from '@jagveerllc/platform/http';
import { RegionDatePipe } from '@jagveerllc/platform/i18n';
import { ConfirmService, LoadErrorComponent, trackUnsavedChanges } from '@jagveerllc/platform/ui';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';
import { Connections, dateInput, Grant, names } from '../actions/types';

@Component({
  selector: 'app-connections-page',
  imports: [FormsModule, LoadErrorComponent, RegionDatePipe, RouterLink],
  templateUrl: './connections.page.html',
})
export class ConnectionsPage {
  readonly p = inject(Portfolio);
  readonly names = names;
  readonly login = inject(ActivatedRoute).snapshot.queryParamMap.get('login');
  private readonly confirm = inject(ConfirmService);
  private readonly form = viewChild(NgForm);
  readonly connections = load(async () => {
    const [{ channels }, items] = await Promise.all([
      this.p.get<Connections>('/connections', { limit: 1 }),
      this.p.all<Grant>('/connections'),
    ]);
    return { channels, items };
  });
  readonly available = computed(
    () => this.connections.result()?.channels.filter((c) => c.enabled) ?? []
  );
  readonly unavailable = computed(() => {
    const groups = new Map<string, string[]>();
    for (const channel of this.connections.result()?.channels ?? []) {
      if (channel.enabled) continue;
      const reason = channel.reason || 'This channel is unavailable.';
      const group = groups.get(reason) ?? [];
      group.push(names[channel.channel] ?? channel.channel);
      groups.set(reason, group);
    }
    return Array.from(groups, ([reason, channels]) => ({ reason, channels: channels.join(' · ') }));
  });
  readonly grants = computed(() =>
    this.connections
      .result()
      ?.items.filter((g) => !this.p.productId() || g.productId === this.p.productId())
  );
  readonly products = computed(() => this.p.products().filter((p) => !p.isSample));
  readonly connecting = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly hints: Record<string, string> = {
    caxadia:
      'Choose a workspace key with read access. Include post permission to publish original posts and replies.',
    resend:
      'Use a dedicated sending-only key for a verified domain. Enter the exact sender approved by your operator. Configure a signed webhook before sending.',
    x: 'Publishes your own posts. It can’t reply to others or send messages.',
    linkedin: 'Publishes public posts to your own profile, not to a company page.',
    instagram: 'Publishes a photo to a Business or Creator account.',
  };
  productId = '';
  author = '';
  token = '';
  webhookSecret = '';
  webhookId: string | null = null;
  readonly origin = location.origin;
  expiresAt = '';
  canPublish = false;

  constructor() {
    trackUnsavedChanges(() => !!this.form()?.dirty);
    effect(() => {
      this.p.productId();
      untracked(() => this.start(''));
    });
  }

  start(channel: string) {
    this.error.set('');
    this.connecting.set(channel);
    this.chooseProduct(this.p.productId() ?? this.products()[0]?.id ?? '');
  }

  canConnect(channel: string) {
    return this.available().some((c) => c.channel === channel);
  }

  /** Its drafts keep the account when the same one is connected for the same product. */
  again(grant: Grant) {
    this.start(grant.channel);
    this.chooseProduct(grant.productId);
    document.getElementById('connect-' + grant.channel)?.scrollIntoView({ block: 'center' });
  }

  chooseProduct(id: string) {
    this.productId = id;
    this.webhookId = this.connecting() === 'resend' ? crypto.randomUUID() : null;
    this.author = this.token = this.webhookSecret = '';
    this.expiresAt = dateInput(new Date(Date.now() + 30 * 86400000));
    this.canPublish = false;
  }

  async save(oauth: boolean) {
    if (this.busy() || !this.products().some((p) => p.id === this.productId)) return;
    const productId = this.productId;
    const channel = this.connecting();
    this.busy.set(true);
    this.error.set('');
    try {
      if (oauth) {
        const { authorizationUrl } = await this.p.post<{ authorizationUrl: string }>(
          '/connections/oauth',
          {
            productId: this.productId,
            channel: this.connecting(),
            canPublish: this.canPublish,
            expiresAt: new Date(this.expiresAt).toISOString(),
          },
          inlineErrors()
        );
        this.form()?.form.markAsPristine();
        if (productId === this.productId && channel === this.connecting())
          location.assign(authorizationUrl);
        return;
      }
      const account = {
        channel: this.connecting(),
        productId: this.productId,
        author: this.author,
        token: this.token,
        webhookId: this.webhookId,
        webhookSecret: this.webhookSecret,
        canPublish: this.canPublish,
        expiresAt: new Date(this.expiresAt).toISOString(),
      };
      await this.p.post('/connections', account, inlineErrors());
      if (productId === this.productId && channel === this.connecting()) this.start('');
      this.connections.refresh();
    } catch (error) {
      this.token = this.webhookSecret = '';
      this.error.set(errorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  async remove(grant: Grant) {
    const sure = await this.confirm.ask({
      title: `Disconnect ${grant.author}?`,
      message:
        'Its pending actions are canceled. A send in progress may already have reached the provider.',
      confirmLabel: 'Disconnect account',
      cancelLabel: 'Keep account',
    });
    if (!sure || this.busy()) return;
    this.busy.set(true);
    try {
      await this.p.delete('/connections/' + grant.id);
      this.connections.refresh();
    } catch {
      /* reported by interceptor */
    } finally {
      this.busy.set(false);
    }
  }
}
