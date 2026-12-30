import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { Workspaces } from '@jagveerllc/platform/shell';
import { provideTestApp } from '@jagveerllc/platform/testing';
import { Team } from '@/core/team';
import { nothing, testPortfolio, withAi } from '@/core/testing';
import { Portfolio } from '@/portfolio';
import { ActionDetail } from './action-detail';
import { ActionEditor } from './action-editor';
import { ActionsPage } from './actions.page';
import { ConnectionsPage } from '../settings/connections.page';
import { Action } from './types';

const action = {
  id: 'one',
  productId: 'mine',
  title: 'Submit a talk',
  body: 'First version',
  channel: 'manual',
  status: 'draft',
  cost: 0,
  currency: 'USD',
  revision: 1,
} as unknown as Action;
const changed = { ...action, title: 'Submit a workshop', body: 'Their version', revision: 2 };
const conflict = new HttpErrorResponse({
  status: 409,
  error: { type: 'conflict', title: 'This changed. Reload it.' },
});

function setup(
  answers: Record<string, unknown>,
  query: Record<string, string> = {},
  kind = 'Team',
  models: object[] = []
) {
  const portfolio = testPortfolio({
    products: signal<object[]>([{ id: 'mine', name: 'Acme Tools' }]),
    productId: () => null,
    product: () => undefined,
    team: new Team(),
    name: () => 'Acme Tools',
    base: () => '/api',
    link: (path: string) => ['/w', 'acme', ...path.split('/')],
    get: vi.fn(async (path: string, params?: object) => {
      void params;
      return answers[path] ?? nothing();
    }),
    put: vi.fn<(path: string, body: Partial<Action>) => Promise<Action>>(),
    post: vi.fn<(path: string, body: object) => Promise<unknown>>(),
    workspace: { canEdit: () => true, canManage: () => true, current: () => ({ kind }) },
  });
  TestBed.configureTestingModule({
    providers: [
      provideTestApp({ config: { settings: { ai: { provider: null, models, matching: null } } } }),
      { provide: Portfolio, useValue: portfolio },
      {
        provide: ActivatedRoute,
        useValue: {
          queryParamMap: of(convertToParamMap(query)),
          snapshot: { queryParamMap: convertToParamMap(query) },
        },
      },
    ],
  });
  if (models.length) withAi(TestBed.inject(Workspaces));
  return portfolio;
}

async function show(type: typeof ActionEditor | typeof ActionDetail, inputs: object) {
  const fixture = TestBed.createComponent<ActionEditor | ActionDetail>(type);
  for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value);
  await fixture.whenStable();
  const page: HTMLElement = fixture.nativeElement;
  return {
    fixture,
    page,
    text: () => page.textContent!.replace(/\s+/g, ' '),
    field: (name: string) =>
      page.querySelector<HTMLInputElement | HTMLTextAreaElement>(`[name="${name}"]`)!,
    click: async (name: string) => {
      [...page.querySelectorAll('button')].find((b) => b.textContent!.trim() === name)!.click();
      await fixture.whenStable();
    },
  };
}

describe('Actions', () => {
  it('lists what is open first, and one campaign where the link names it', async () => {
    const p = setup({ '/actions': { items: [action], nextCursor: 'next' } }, { campaignId: 'c' });
    const fixture = TestBed.createComponent(ActionsPage);
    await fixture.whenStable();
    const page: HTMLElement = fixture.nativeElement;
    const lists = () => p.get.mock.calls.filter(([path]) => path === '/actions');
    expect(lists().at(-1)![1]).toMatchObject({ campaignId: 'c', status: 'open', mine: null });
    expect(page.textContent).toContain('Showing one campaign.');
    expect(page.textContent).toContain('Submit a talk');
    expect(page.querySelector('app-load-more button')).not.toBeNull();
    [...page.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'all')!.click();
    page.querySelector<HTMLInputElement>('[type="checkbox"]')!.click();
    await fixture.whenStable();
    expect(lists().at(-1)![1]).toMatchObject({ campaignId: 'c', status: null, mine: true });
  });

  const connections = { items: [], channels: [] };

  it('keeps what was typed when someone else changed the draft, and shows their version', async () => {
    const p = setup({ '/connections': connections, '/actions/one': changed });
    p.put.mockRejectedValueOnce(conflict).mockResolvedValueOnce({ ...changed, revision: 3 });
    const { text, field, click } = await show(ActionEditor, { action });
    field('body').value = 'My version';
    field('body').dispatchEvent(new Event('input'));
    await click('Save draft');
    expect(text()).toContain('What you typed is still here');
    expect(text()).toContain('Their version');
    expect(field('body').value).toBe('My version');
    await click('Save draft');
    expect(p.put.mock.calls.map(([, body]) => [body.body, body.revision])).toEqual([
      ['My version', 1],
      ['My version', 2],
    ]);
  });

  it('starts a draft from the opportunity that the link names', async () => {
    const found = {
      title: 'Call for talks',
      nextStep: 'Send a proposal.',
      url: 'https://a.example',
      deadline: '2027-03-01',
      history: [
        { decision: 'qualify', reason: 'They want live demos.' },
        { decision: 'snooze', reason: 'After the holidays.' },
      ],
    };
    const answers = { '/connections': connections, '/opportunities/found': found };
    setup(answers, { opportunityId: 'found' });
    const { page, text, field } = await show(ActionEditor, {});
    expect(page.querySelector('[name="note"]')).toBeNull();
    expect(text()).toContain('For the opportunity “Call for talks”. Send a proposal.');
    expect(field('title').value).toBe('Call for talks');
    expect(field('destination').value).toBe('https://a.example');
    expect(field('body').value).toBe('They want live demos.');
    expect(field('due').value).toBe('2027-03-01T12:00');
    expect(text()).toContain('time zone isn’t confirmed');
    expect(field('product').disabled).toBe(true);
  });

  it('starts a follow-up in a week, with the facts of the product at hand', async () => {
    const p = setup({ '/connections': connections }, { title: 'Follow up: A pitch', days: '7' });
    p.products.set([{ id: 'mine', name: 'Acme Tools', kit: 'Free for schools.' }]);
    const { fixture, text, field, click } = await show(ActionEditor, {});
    const days = (Date.parse(field('due').value) - Date.now()) / 86_400_000;
    expect(Math.round(days)).toBe(7);
    field('body').value = 'Hello again';
    field('body').dispatchEvent(new Event('input'));
    await click('Add this product’s facts');
    await fixture.whenStable();
    expect(field('body').value).toBe('Hello again\n\nFree for schools.');
    expect(text()).not.toContain('Add this product’s facts');
  });

  it('drafts with AI, and gives the person’s own text back', async () => {
    const found = { title: 'Who writes your invoices?', history: [] };
    const answers = { '/connections': connections, '/opportunities/found': found };
    const helium = {
      id: 'gemini-helium',
      name: 'Gemini Helium',
      usageMultiplier: 1,
      default: true,
    };
    const p = setup(answers, { opportunityId: 'found' }, 'Team', [
      { ...helium, maxCostUsd: 0.872, draftCostUsd: 0.0244 },
    ]);
    const { fixture, text, field, click } = await show(ActionEditor, {});
    expect(text()).toContain('to the AI model of this installation. Up to $0.03 of');
    const type = (name: string, value: string) => {
      field(name).value = value;
      field(name).dispatchEvent(new Event('input'));
    };
    type('body', 'My own notes');
    type('note', 'Mention the free plan ');
    p.post.mockResolvedValueOnce({ text: 'Hello, I made Billsy.' });
    await click('Draft with AI');
    expect(p.post.mock.lastCall).toEqual([
      '/opportunities/found/draft',
      { note: 'Mention the free plan', model: null },
    ]);
    expect(field('body').value).toBe('Hello, I made Billsy.');
    expect(text()).toContain('fill in what is in [brackets]');
    await click('Undo');
    await fixture.whenStable();
    expect(field('body').value).toBe('My own notes');
  });

  it('uses the AI draft when the opportunity notes arrive mid-request and restores them on Undo', async () => {
    let load!: (value: object) => void;
    const opportunity = new Promise<object>((resolve) => (load = resolve));
    const p = setup(
      { '/connections': connections, '/opportunities/found': opportunity },
      { opportunityId: 'found' },
      'Team',
      [{ id: 'helium', name: 'Helium', usageMultiplier: 1, default: true, draftCostUsd: 0.02 }]
    );
    const { field, click, fixture } = await show(ActionEditor, {});
    let finish!: (value: object) => void;
    p.post.mockReturnValueOnce(new Promise<object>((resolve) => (finish = resolve)));
    await click('Draft with AI');
    load({ title: 'A pitch', history: [{ decision: 'qualify', reason: 'Original notes' }] });
    await fixture.whenStable();
    expect(field('body').value).toBe('Original notes');
    finish({ text: 'Suggested text' });
    await fixture.whenStable();
    expect(field('body').value).toBe('Suggested text');
    await click('Undo');
    expect(field('body').value).toBe('Original notes');
  });

  it('keeps edits made while AI writes and offers its answer separately', async () => {
    const p = setup(
      { '/connections': connections, '/opportunities/found': { title: 'A pitch', history: [] } },
      { opportunityId: 'found' },
      'Team',
      [{ id: 'helium', name: 'Helium', usageMultiplier: 1, default: true, draftCostUsd: 0.02 }]
    );
    const { field, click, text } = await show(ActionEditor, {});
    p.post.mockResolvedValueOnce({ text: 'Suggested text' });
    const writing = click('Draft with AI');
    field('body').value = 'My new text';
    field('body').dispatchEvent(new Event('input'));
    await writing;
    expect(field('body').value).toBe('My new text');
    expect(text()).toContain('Suggested text');
    await click('Use AI draft');
    expect(field('body').value).toBe('Suggested text');
    await click('Undo');
    expect(field('body').value).toBe('My new text');
  });

  it('shows the new version instead of deciding about the old one', async () => {
    const p = setup({ '/actions/one': action });
    const { text, click } = await show(ActionDetail, { id: 'one' });
    p.get.mockResolvedValue(changed);
    p.post.mockRejectedValueOnce(conflict).mockResolvedValueOnce({ ...changed, status: 'review' });
    await click('Submit for review');
    expect(text()).toContain('Read what it says now before you go on.');
    expect(text()).toContain('Their version');
    await click('Submit for review');
    expect(p.post.mock.lastCall).toEqual([
      '/actions/one/submit',
      expect.objectContaining({ revision: 2 }),
      expect.anything(),
    ]);
    expect(text()).toContain('In review');
  });

  it('is done in one step where nobody else reviews it', async () => {
    const p = setup({ '/actions/one': action }, {}, 'Personal');
    const done = { ...action, status: 'completed', minutes: 90, opportunityId: 'found' };
    p.post.mockResolvedValueOnce(done);
    const { fixture, page, text, click } = await show(ActionDetail, { id: 'one' });
    expect(text()).not.toContain('Submit for review');
    const minutes = page.querySelector<HTMLInputElement>('[type="number"]')!;
    minutes.value = '90';
    minutes.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    await click('Mark as done');
    expect(p.post.mock.lastCall![0]).toBe('/actions/one/complete');
    expect(p.post.mock.lastCall![1]).toMatchObject({ minutes: 90 });
    expect(text()).toContain('Took 1 h 30 min');
    expect(text()).toContain('Record a result');
    const next = [...page.querySelectorAll('a')].find((a) => a.textContent!.includes('Follow up'))!;
    const query = new URL(next.href).searchParams;
    expect(query.get('title')).toBe('Follow up: Submit a talk');
    expect([query.get('opportunityId'), query.get('days')]).toEqual(['found', '7']);
  });

  it('sends a message only after its preview was checked', async () => {
    const review = { ...action, status: 'review', connectionId: 'account', author: 'Acme' };
    const preview = {
      action: review,
      previewToken: 'exact',
      finalBody: 'The exact text',
      accountId: '@acme',
      endpoint: 'https://api.example',
      expiresAt: '2026-12-22T10:00:00Z',
    };
    const p = setup({ '/actions/one': review });
    p.post.mockResolvedValueOnce(preview).mockResolvedValueOnce({ ...review, status: 'queued' });
    const { fixture, page, text, click } = await show(ActionDetail, { id: 'one' });
    await click('Preview delivery');
    expect(text()).toContain('The exact text');
    await click('Approve and send now');
    expect(p.post).toHaveBeenCalledTimes(1);
    page.querySelector<HTMLInputElement>('[type="checkbox"]')!.click();
    await fixture.whenStable();
    await click('Approve and send now');
    expect(p.post.mock.lastCall![1]).toMatchObject({ previewToken: 'exact', revision: 1 });
    expect(text()).toContain('Queued');
  });
});

describe('Connections', () => {
  it('connects an account again for the same product', async () => {
    const grant = {
      channel: 'x',
      canRead: false,
      isTeam: false,
      expiresAt: '2027-01-05T00:00:00Z',
    };
    const portfolio = setup({
      '/connections': {
        items: [
          { ...grant, id: 'a', productId: 'mine', author: '@works', canPublish: true },
          { ...grant, id: 'b', productId: 'other', author: '@ended', connectAgain: true },
        ],
        channels: [{ channel: 'x', oauth: true, enabled: true }],
      },
    });
    portfolio.products.set([
      { id: 'mine', name: 'Acme Tools' },
      { id: 'other', name: 'Acme Books' },
    ]);
    const fixture = TestBed.createComponent(ConnectionsPage);
    fixture.autoDetectChanges();
    await fixture.whenStable();
    const page: HTMLElement = fixture.nativeElement;
    await vi.waitFor(() => expect(page.textContent).toContain('Not connected any more'));
    const again = Array.from(page.querySelectorAll('button')).filter((button) =>
      button.textContent!.includes('Connect again')
    );
    expect(again.map((button) => button.textContent!.replace(/\s+/g, ' ').trim())).toEqual([
      'Connect again @ended',
    ]);
    Element.prototype.scrollIntoView ??= () => undefined;
    again[0].click();
    await fixture.whenStable();
    expect(page.querySelector<HTMLSelectElement>('select[name=product]')!.value).toBe('other');
    expect(page.textContent).toContain('Continue to X');
  });
});
