import { HttpErrorResponse } from '@angular/common/http';
import { signal, Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { provideTestApp } from '@jagveerllc/platform/testing';
import { ConfirmService } from '@jagveerllc/platform/ui';
import { Team } from '@/core/team';
import { nothing, testPortfolio } from '@/core/testing';
import { Portfolio } from '@/portfolio';
import { CampaignsPage } from './campaigns.page';
import { ContactsPage } from './contacts.page';
import { dueOn, LaunchPlan } from './launch-plan';
import { best, range, ReportPage } from './report';

const products = [
  { id: 'mine', name: 'Acme Tools', isSample: false },
  { id: 'sample', name: 'Example Lab', isSample: true },
];

async function open(
  type: Type<unknown>,
  query: Record<string, string>,
  answers: Record<string, unknown>,
  inputs: Record<string, unknown> = {}
) {
  const params = new BehaviorSubject(convertToParamMap(query));
  const get = vi.fn(async (path: string, input?: Record<string, unknown>) => {
    void input;
    const answer = answers[input?.['kind'] ? `${path}?${input['kind']}` : path];
    if (answer instanceof Error || answer instanceof HttpErrorResponse) throw answer;
    return answer ?? nothing();
  });
  const post = vi.fn<(path: string, body: object) => Promise<unknown>>();
  const put = vi.fn<(path: string, body: object) => Promise<unknown>>();
  const remove = vi.fn(async () => undefined);
  TestBed.configureTestingModule({
    providers: [
      provideTestApp({
        config: { settings: { ai: { provider: null, models: [], matching: null } } },
      }),
      { provide: ActivatedRoute, useValue: { queryParamMap: params } },
      {
        provide: Portfolio,
        useValue: testPortfolio({
          products: signal(products),
          product: () => null,
          productId: () => null,
          team: new Team(),
          name: (id: string) => products.find((p) => p.id === id)?.name,
          link: (path: string) => ['/w', 'acme', ...path.split('/')],
          get,
          post,
          put,
          delete: remove,
          workspace: {
            canEdit: () => true,
            canManage: () => true,
            current: () => ({ name: 'Acme' }),
          },
        }),
      },
    ],
  });
  const fixture = TestBed.createComponent(type);
  for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value);
  // One answer can lead to the next request.
  const settle = async () => {
    for (let i = 0; i < 5; i++) await fixture.whenStable();
  };
  await settle();
  const page: HTMLElement = fixture.nativeElement;
  const click = async (name: string) => {
    [...page.querySelectorAll('button')].find((b) => b.textContent!.trim() === name)!.click();
    await settle();
  };
  const text = () => page.textContent!.replace(/\s+/g, ' ');
  return { fixture, settle, params, get, post, put, remove, page, click, text };
}

describe('Campaigns', () => {
  const campaigns = [
    { id: 'c', productId: 'sample', name: 'Spring', goal: 'Sign up', revision: 1 },
  ];
  const report = { sample: true, from: '2026-12-01', to: '2026-12-22', rows: [] };

  it('opens a linked campaign with the report of its product', async () => {
    const answers = {
      '/campaigns': { items: campaigns },
      '/analytics': report,
      '/actions': { items: [] },
    };
    const { get, text } = await open(CampaignsPage, { campaignId: 'c' }, answers);
    const reports = get.mock.calls.filter(([path]) => path === '/analytics');
    expect(reports).toHaveLength(1);
    expect(reports[0][1]).toMatchObject({ productId: 'sample', campaignId: 'c' });
    expect(text()).toContain('No results in this period');
  });

  it('leads with what people recorded while the product reports nothing itself', async () => {
    const row = {
      productId: 'mine',
      actionId: 'a',
      channel: 'manual',
      visits: 0,
      verifiedSignups: 0,
      verifiedActivations: 0,
      firstTouchActivations: 0,
      verifiedRevenueCents: 0,
      minutes: 30,
      spendCents: 0,
      manual: [{ kind: 'reply', count: 3, revenueCents: 0 }],
    };
    const items = [{ id: 'a', productId: 'mine', title: 'Give a talk', status: 'completed' }];
    const answers = { '/analytics': { ...report, rows: [row] }, '/actions': { items } };
    const { text } = await open(CampaignsPage, {}, answers);
    expect(text()).toMatch(/replies ?3/);
    expect(text()).toContain('30 min');
    expect(text()).not.toContain('Verified activity');
    expect(text()).not.toContain('0 visits');
    expect(text()).not.toContain('$0.00');
  });

  it('shows each recorded result with what it said before', async () => {
    const result = { actionId: 'a', kind: 'reply', minutes: 0, spendCents: 0, revenueCents: 0 };
    const outcomes = [
      { ...result, id: 'new', count: 2, occurredAt: '2026-12-02T12:00:00Z', note: 'Two asked.' },
      {
        ...result,
        id: 'old',
        count: 5,
        occurredAt: '2026-12-01T12:00:00Z',
        replacedAt: '2026-12-03T12:00:00Z',
        replacedBy: 'new',
      },
    ];
    const items = [{ id: 'a', productId: 'mine', title: 'Give a talk', status: 'completed' }];
    const answers = {
      '/analytics': report,
      '/actions': { items },
      '/outcomes': { items: outcomes },
    };
    const { text } = await open(CampaignsPage, {}, answers);
    expect(text()).toContain('2 replies');
    expect(text()).toContain('Two asked.');
    expect(text()).toMatch(/Before .*: 5 replies/);
    expect(text()).toContain('Correct 2 replies');
    expect(text()).not.toContain('Correct 5 replies');
  });

  it('says that the campaign of a link is gone', async () => {
    const answers = { '/campaigns': { items: campaigns }, '/analytics': report };
    const { get, page, text } = await open(CampaignsPage, { campaignId: 'gone' }, answers);
    expect(text()).toContain('This campaign isn’t here');
    expect(page.querySelector('.empty-state a')!.getAttribute('href')).toBe('/w/acme/campaigns');
    expect(get.mock.calls.map(([path]) => path)).not.toContain('/analytics');
  });

  it('deletes a campaign after a question', async () => {
    const answers = { '/campaigns': { items: campaigns }, '/analytics': report };
    const { get, remove, click } = await open(CampaignsPage, { campaignId: 'c' }, answers);
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
    await click('Delete');
    expect(remove).not.toHaveBeenCalled();
    ask.mockResolvedValueOnce(true);
    get.mockClear();
    await click('Delete');
    expect(remove).toHaveBeenCalledExactlyOnceWith('/campaigns/c?revision=1');
    expect(get.mock.calls.map(([path]) => path)).toContain('/campaigns');
  });

  it('reads the campaign and its actions again when the launch plan closes', async () => {
    const answers = { '/campaigns': { items: campaigns }, '/analytics': report };
    const { get, click } = await open(CampaignsPage, { campaignId: 'c' }, answers);
    await click('Plan a launch');
    get.mockClear();
    await click('Cancel');
    const read = get.mock.calls.map(([path]) => path);
    expect(read).toEqual(expect.arrayContaining(['/campaigns', '/actions']));
  });

  it('offers a retry instead of an empty report when loading failed', async () => {
    const answers = { '/analytics': new Error(), '/actions': { items: [] } };
    const { text } = await open(CampaignsPage, {}, answers);
    expect(text()).toContain('Couldn’t load the report.');
    expect(text()).not.toContain('No results in this period');
  });
});

describe('Report', () => {
  const row = { productId: 'mine', product: 'Acme Tools', spendCents: 0, salesCents: 0 };
  const done = { ...row, doneAt: '2026-12-10T12:00:00Z' };
  const rows = [
    { ...done, title: 'Pitch', kind: 'newsletter', minutes: 60, results: [reply(3)] },
    { ...done, title: 'Answer', kind: 'post', minutes: 90, results: [reply(1)] },
    { ...row, title: 'A talk', minutes: 0, results: [{ kind: 'declined', count: 2 }] },
  ];
  const report = {
    from: '2026-12-01T00:00:00Z',
    to: '2026-12-22T12:00:00Z',
    rows,
    verified: [{ productId: 'mine', visits: 5, signups: 1, activations: 0, salesCents: 900 }],
  };
  function reply(count: number) {
    return { kind: 'reply', count };
  }

  it('says what was done, what came of it and what brought the most for the time', async () => {
    const { text, page } = await open(ReportPage, {}, { '/report': report });
    expect(text()).toContain('Actions done2');
    expect(text()).toContain('Time2 h 30 min');
    expect(text()).toContain('4 replies, 2 rejections');
    expect(text()).toContain('5 visits, 1 signup, $9.00 net sales');
    expect(text()).toContain('Newsletters brought the most for the time: 3 good results in 1 h.');
    const places = [...page.querySelectorAll('[aria-label="What worked"] td:first-child')];
    expect(places.map((p) => p.textContent)).toEqual(['Newsletters', 'Posts', 'Other work']);
    expect(text()).toContain('Done earlier · Acme Tools · Other work');
  });

  it('draws no conclusion without something to compare', () => {
    const place = { label: 'Posts', minutes: 60, good: 2 };
    expect(best([place])).toBeUndefined();
    expect(best([place, { label: 'Events', minutes: 0, good: 9 }])).toBeUndefined();
    expect(
      best([
        { ...place, good: 0 },
        { ...place, good: 0 },
      ])
    ).toBeUndefined();
  });

  it('counts months in the person’s own time zone', () => {
    const now = new Date(2027, 0, 15, 9);
    const start = (month: number) => new Date(2027, month, 1).toISOString();
    expect(range('month', now)).toEqual({ from: start(0) });
    expect(range('last', now)).toEqual({ from: start(-1), to: start(0) });
  });

  it('says why a report is refused', async () => {
    const refused = new HttpErrorResponse({
      status: 413,
      error: { detail: 'Choose one product or a shorter time.' },
    });
    const { text } = await open(ReportPage, {}, { '/report': refused });
    expect(text()).toContain('Choose one product or a shorter time.');
  });
});

describe('Launch plan', () => {
  const campaign = { id: 'c', productId: 'mine', name: 'Launch', goal: 'Try it', revision: 1 };
  const place = { text: '', status: 'new', recommendation: 'investigate', revision: 4 };
  const answers = {
    '/opportunities?podcast': {
      items: [
        {
          ...place,
          id: 'show',
          title: 'The Show',
          recommendation: 'act',
          url: 'https://a.example',
        },
        { ...place, id: 'old', title: 'Already asked', progress: 'planned' },
      ],
    },
    '/opportunities?newsletter': { items: [] },
    '/opportunities?launch': {
      items: [{ ...place, id: 'site', title: 'The Site', status: 'qualified' }],
    },
    '/opportunities?group': { items: [{ ...place, id: 'club', title: 'The Club' }] },
  };

  it('makes an action for each chosen place and goes on after a mistake', async () => {
    const planned = { ...campaign, launchOn: '2050-06-29', revision: 2 };
    const opened = await open(LaunchPlan, {}, answers, { campaign });
    const { fixture, page, settle, post, put, click, text } = opened;
    const saved = vi.fn();
    (fixture.componentInstance as LaunchPlan).closed.subscribe(saved);
    expect(text()).not.toContain('Already asked');
    const boxes = [...page.querySelectorAll<HTMLInputElement>('fieldset input')];
    expect(boxes.map((box) => [box.name, box.checked])).toEqual([
      ['show', true],
      ['site', true],
      ['club', false],
    ]);
    const day = page.querySelector<HTMLInputElement>('[type="date"]')!;
    day.value = '2050-06-29';
    day.dispatchEvent(new Event('input'));
    await settle();
    put.mockResolvedValue(planned);
    const refused = new HttpErrorResponse({ status: 503 });
    post.mockResolvedValueOnce({}).mockResolvedValueOnce({}).mockRejectedValueOnce(refused);
    await click('Make the plan');
    expect(saved).not.toHaveBeenCalled();
    expect(page.querySelector('[role="alert"]')).not.toBeNull();

    // A place that can't be used is said. One that somebody else added meanwhile is done.
    const detail = 'This opportunity is unavailable.';
    post.mockRejectedValueOnce(new HttpErrorResponse({ status: 409, error: { detail } }));
    await click('Make the plan');
    expect(saved).not.toHaveBeenCalled();
    expect(text()).toContain(detail);
    const exists = { type: 'action-exists', title: 'Already planned' };
    post.mockRejectedValueOnce(new HttpErrorResponse({ status: 409, error: exists }));
    await click('Make the plan');
    expect(saved).toHaveBeenCalled();
    expect(put).toHaveBeenCalledTimes(1);
    expect(put.mock.calls[0][1]).toMatchObject({ launchOn: '2050-06-29', revision: 1 });
    expect(post.mock.calls.map(([path]) => path)).toEqual([
      '/actions',
      '/opportunities/show/review',
      '/actions',
      '/actions',
      '/actions',
    ]);
    expect(post.mock.calls[0][1]).toMatchObject({
      title: 'Pitch The Show',
      opportunityId: 'show',
      campaignId: 'c',
      destination: 'https://a.example',
      dueAt: new Date(2050, 5, 1, 12).toISOString(),
    });
    expect(post.mock.calls[1][1]).toMatchObject({ decision: 'qualify', revision: 4 });
  });

  it('is never due in the past or after the place closed', () => {
    const now = new Date(2027, 0, 10, 9);
    expect(dueOn('2027-03-01', 28, undefined, now)).toEqual(new Date(2027, 1, 1, 12));
    expect(dueOn('2027-03-01', 0, '2027-02-10', now)).toEqual(new Date(2027, 1, 10, 12));
    expect(dueOn('2027-01-20', 28, undefined, now)).toEqual(new Date(2027, 0, 11, 9));
  });
});

describe('Contacts', () => {
  it('opens the contact in the link and goes back to the list', async () => {
    const contact = { id: 'x', productId: 'mine', name: 'Alex', email: 'alex@example.org' };
    const answers = {
      '/contacts': { items: [contact] },
      '/contacts/x': { contact, history: [], match: null, actions: [] },
    };
    const { settle, params, text } = await open(ContactsPage, { contactId: 'x' }, answers);
    expect(text()).toContain('Contact history');
    params.next(convertToParamMap({}));
    await settle();
    expect(text()).not.toContain('Contact history');
  });

  it('goes on after the first contacts', async () => {
    const contact = { id: 'x', productId: 'mine', name: 'Alex', stage: 'interested' };
    const first = { '/contacts': { items: [contact], nextCursor: 'next' } };
    const { get, click, text } = await open(ContactsPage, { q: 'conf' }, first);
    get.mockResolvedValueOnce({ items: [{ ...contact, id: 'y', name: 'Kim' }] });
    await click('Load more');
    expect(get.mock.lastCall).toEqual([
      '/contacts',
      { productId: null, q: 'conf', cursor: 'next' },
    ]);
    expect(text()).toMatch(/Alex.*Kim/);
    expect(text()).not.toContain('Load more');
  });

  it('starts a contact with the match where they met', async () => {
    const query = { new: 'true', opportunityId: 'm', source: 'Call for talks' };
    const { page, params, settle } = await open(ContactsPage, query, {});
    const source = page.querySelector<HTMLInputElement>('input[name="source"]')!;
    expect(source.value).toBe('Call for talks');
    params.next(convertToParamMap({}));
    await settle();
    expect(page.querySelector('input[name="source"]')).toBeNull();
  });

  it('shows what a file would do before it adds anyone', async () => {
    const { page, settle, post, text, click } = await open(ContactsPage, {}, {});
    const row = { name: 'Grace', email: 'grace@example.org', source: 'Workshop', consent: true };
    post.mockResolvedValue({ created: 1, duplicates: 2, errors: [], items: [row] });
    await click('Import a file');
    const input = page.querySelector<HTMLInputElement>('input[type="file"]')!;
    const file = new File(['name,email,source'], 'people.csv');
    Object.defineProperty(input, 'files', { value: [file] });
    input.dispatchEvent(new Event('change'));
    await settle();
    await click('Preview import');
    expect(text()).toContain('1 new · 2 duplicates');
    expect(text()).toContain('Grace · grace@example.org Opted inWorkshop');
    await click('Confirm import');
    const sent = { productId: 'mine', data: 'name,email,source', mapping: {} };
    expect(post.mock.calls).toEqual([
      ['/contacts/import', { ...sent, preview: true }],
      ['/contacts/import', { ...sent, preview: false }],
    ]);
    expect(page.querySelector('input[type="file"]')).toBeNull();
  });
});
