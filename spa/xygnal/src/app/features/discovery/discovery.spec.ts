import { TestBed } from '@angular/core/testing';
import { signal, Type } from '@angular/core';
import { AiModelChoice } from '@jagveerllc/platform/shell';
import { provideTestApp } from '@jagveerllc/platform/testing';
import { load } from '@/core/load';
import { Opportunity, summary } from './discovery';
import { dollars } from '@/core/ai';
import { ExplorePage } from './explore.page';
import { Feed, FindFeed, tagged } from './find-feed';
import { NoMatches } from './no-matches';
import { Research } from './research';
import { Review } from './review';
import { SourcesPage } from './sources.page';
import { TodayPage } from './today.page';
import { Team } from '@/core/team';
import { nothing, testPortfolio } from '@/core/testing';
import { Portfolio } from '@/portfolio';

const helium = {
  id: 'gemini-helium',
  name: 'Gemini Helium',
  usageMultiplier: 1,
  default: true,
  maxCostUsd: 0.872,
};
const access = {
  enabled: true,
  reason: null,
  upgrade: false,
  offer: null,
  remaining: 2,
  maxLength: 200,
};

describe('Discovery evidence', () => {
  it('says in a list what the post is, or why the model picked it', () => {
    const item = { text: ' Python developers ', nextStep: 'Verify dates' } as Opportunity;
    expect(summary(item)).toBe('Python developers');
    expect(summary({ ...item, text: '' })).toBe('Verify dates');
    expect(summary({ ...item, byAi: true, reason: 'Asks for a host.' })).toBe('Asks for a host.');
  });

  it('does not replace the new product with results from the previous one', async () => {
    let finish!: (v: string) => void;
    const stale = new Promise<string>((resolve) => (finish = resolve));
    const selected = signal('first');
    const state = TestBed.runInInjectionContext(() =>
      load(() => (selected() === 'first' ? stale : Promise.resolve('new')))
    );
    TestBed.tick();
    selected.set('second');
    TestBed.tick();
    await Promise.resolve();
    finish('old');
    await stale;
    expect(state.result()).toBe('new');
  });

  it('keeps the old answer on the page while it asks again, and says when that failed', async () => {
    const answers = [Promise.resolve('one'), Promise.reject(new Error()), Promise.resolve('two')];
    const state = TestBed.runInInjectionContext(() => load(() => answers.shift()!));
    TestBed.tick();
    await Promise.resolve();
    expect(state.result()).toBe('one');
    state.refresh();
    TestBed.tick();
    expect([state.result(), state.loading(), state.busy()]).toEqual(['one', false, true]);
    await Promise.resolve();
    await Promise.resolve();
    expect(state.error()).toBeTruthy();
    state.refresh();
    TestBed.tick();
    await Promise.resolve();
    expect([state.result(), state.error(), state.busy()]).toEqual(['two', null, false]);
  });

  it('isolates transient suggestions and drops the response after switching products', async () => {
    const productId = signal('product-one');
    const post = vi.fn(async () => ({
      answer: 'A synthetic response',
      grounded: true,
      citations: [{ title: 'One', url: 'https://example.org' }],
      suggestionsHtml: '<a href="https://www.google.com/">Search</a>',
    }));
    TestBed.configureTestingModule({
      imports: [Research],
      providers: [
        provideTestApp({
          config: { settings: { ai: { provider: null, models: [helium], matching: null } } },
        }),
        {
          provide: Portfolio,
          useValue: {
            productId,
            products: () => [
              { id: 'product-one', name: 'Product', isSample: false },
              { id: 'product-two', name: 'Other product', isSample: false },
            ],
            get: async () => access,
            post,
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(Research);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const page = fixture.componentInstance;
    page.query = 'Which events are open?';
    await page.search();
    fixture.detectChanges();
    expect(post).toHaveBeenCalledExactlyOnceWith('/research', {
      query: 'Which events are open?',
      productId: 'product-one',
      model: null,
    });
    expect(fixture.nativeElement.querySelector('[data-testid="ai-model"]')).toBeNull();
    const frame: HTMLIFrameElement = fixture.nativeElement.querySelector('iframe');
    expect(frame.getAttribute('sandbox')).not.toMatch(/allow-scripts|allow-same-origin/);
    expect(frame.getAttribute('referrerpolicy')).toBe('no-referrer');
    productId.set('product-two');
    fixture.detectChanges();
    expect(page.answer()).toBeNull();
    expect(page.query).toBe('');
  });

  it('offers only real products and explains that samples need one of your own', async () => {
    const products = signal([{ id: 'sample', name: 'Example Arcade', isSample: true }]);
    TestBed.configureTestingModule({
      imports: [Research],
      providers: [
        provideTestApp({
          config: { settings: { ai: { provider: null, models: [helium], matching: null } } },
        }),
        {
          provide: Portfolio,
          useValue: {
            productId: () => 'sample',
            products,
            link: (path: string) => ['/w', 'team', ...path.split('/')],
            get: async () => access,
            post: vi.fn(),
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(Research);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const page = fixture.componentInstance;
    const element: HTMLElement = fixture.nativeElement;
    expect(page.productId()).toBe('');
    expect(element.querySelector('form')).toBeNull();
    expect(element.textContent).toContain('Add one of your own products first');
    expect(element.querySelector('a')?.getAttribute('href')).toBe('/w/team/settings/products');

    products.set([
      { id: 'sample', name: 'Example Arcade', isSample: true },
      { id: 'mine', name: 'Mine', isSample: false },
    ]);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(page.productId()).toBe('mine');
    const options = [...element.querySelectorAll('option')].map((o) => o.textContent?.trim());
    expect(options).toEqual(['Select a product', 'Mine']);
  });

  const offer = 'https://account.example.com/marketplace?product=xygnal&resource=web-research';
  it.each([
    [
      'the upgrade when the plan lacks it',
      { upgrade: true },
      'https://account.example.com/upgrade',
    ],
    ['the offer when it is sold separately', { offer }, offer],
  ])('says why research is off and links to %s', async (_, off, target) => {
    const post = vi.fn();
    const reason = 'Your plan doesn’t include web research.';
    TestBed.configureTestingModule({
      imports: [Research],
      providers: [
        provideTestApp({
          config: { settings: { ai: { provider: null, models: [helium], matching: null } } },
        }),
        {
          provide: Portfolio,
          useValue: {
            productId: () => 'mine',
            products: () => [{ id: 'mine', name: 'Mine', isSample: false }],
            get: async () => ({ ...access, enabled: false, reason, ...off }),
            workspace: { accountUrl: (key: string) => 'https://account.example.com/' + key },
            post,
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(Research);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const page = fixture.nativeElement as HTMLElement;
    expect(page.textContent).toContain(reason);
    expect([...page.querySelectorAll('.notice a')].map((a) => a.getAttribute('href'))).toEqual([
      target,
    ]);
    expect(page.querySelector('form')).toBeNull();
    fixture.componentInstance.query = 'Research a product';
    await fixture.componentInstance.search();
    expect(post).not.toHaveBeenCalled();
  });

  it('rounds the most a question can cost up to the cent', () => {
    expect(dollars(0.872768)).toBe('0.88');
    expect(dollars(0.87)).toBe('0.87');
  });

  it('counts no questions where usage is unlimited, and asks', async () => {
    const post = vi.fn(async () => ({ answer: 'Answer', grounded: false, citations: [] }));
    TestBed.configureTestingModule({
      imports: [Research],
      providers: [
        provideTestApp({
          config: { settings: { ai: { provider: null, models: [helium], matching: null } } },
        }),
        {
          provide: Portfolio,
          useValue: {
            productId: () => 'mine',
            products: () => [{ id: 'mine', name: 'Mine', isSample: false }],
            get: async () => ({ ...access, remaining: null }),
            post,
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(Research);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.textContent).toContain('Each uses up to');
    expect(element.textContent).not.toContain('left today');
    fixture.componentInstance.query = 'Which events are open?';
    await fixture.componentInstance.search();
    expect(post).toHaveBeenCalledOnce();
  });

  it('asks the chosen model and says what a question to it can cost', async () => {
    const models = [
      helium,
      { ...helium, id: 'gemini-4-neon', name: 'Gemini 4 Neon', usageMultiplier: 2, default: false },
      {
        ...helium,
        id: 'gemini-4-carbon',
        name: 'Gemini 4 Carbon',
        usageMultiplier: 2.6667,
        default: false,
        maxCostUsd: 1.2,
      },
    ];
    const post = vi.fn(async () => ({ answer: 'Answer', grounded: false, citations: [] }));
    TestBed.configureTestingModule({
      imports: [Research],
      providers: [
        provideTestApp({
          config: { settings: { ai: { provider: null, models, matching: null } } },
        }),
        {
          provide: Portfolio,
          useValue: {
            productId: () => 'mine',
            products: () => [{ id: 'mine', name: 'Mine', isSample: false }],
            get: async () => access,
            post,
          },
        },
      ],
    });
    const fixture = TestBed.createComponent(Research);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const page = fixture.componentInstance;
    const element: HTMLElement = fixture.nativeElement;
    expect(element.textContent?.replace(/\s+/g, ' ')).toContain(
      '2 questions left today · Each uses up to $0.88 of this workspace’s usage'
    );

    TestBed.inject(AiModelChoice).choose('gemini-4-carbon');
    fixture.detectChanges();
    expect(element.textContent?.replace(/\s+/g, ' ')).toContain('Each uses up to $1.20');
    page.query = 'Which events are open?';
    await page.search();
    expect(post).toHaveBeenCalledExactlyOnceWith('/research', {
      productId: 'mine',
      query: 'Which events are open?',
      model: 'gemini-4-carbon',
    });
    TestBed.inject(AiModelChoice).choose('gemini-helium');
  });

  /** The page with a workspace whose API gives these answers. */
  async function show<T>(
    type: Type<T>,
    inputs: object,
    answers: Record<string, unknown>,
    role = 'admin'
  ) {
    const post = vi.fn(async (path: string, body: object) => ({ path, body }));
    const get = vi.fn(async (path: string, query?: Record<string, unknown>) => answer(path, query));
    const team = new Team();
    team.members.set([
      { id: 'ada', name: 'Ada', me: true, admin: true },
      { id: 'ben', name: 'Ben', me: false, admin: false },
    ]);
    const answer = (path: string, query?: Record<string, unknown>) =>
      answers[`${path}?${query?.['status']}`] ?? answers[path] ?? nothing();
    const product = { id: 'mine', name: 'Mine', isSample: false };
    const sample = { id: 'sample', name: 'Example', isSample: true };
    TestBed.configureTestingModule({
      providers: [
        provideTestApp({
          config: { settings: { ai: { provider: null, models: [], matching: null } } },
        }),
        {
          provide: Portfolio,
          useValue: testPortfolio({
            products: () => [product, sample],
            product: () => product,
            productId: () => 'mine',
            name: () => 'Mine',
            link: (path: string) => ['/w', 'acme', ...path.split('/')],
            get,
            post,
            team,
            workspace: {
              canEdit: () => role !== 'viewer',
              canManage: () => role === 'admin',
              current: () => null,
            },
          }),
        },
      ],
    });
    const fixture = TestBed.createComponent(type);
    for (const [key, value] of Object.entries(inputs)) fixture.componentRef.setInput(key, value);
    for (let i = 0; i < 5; i++) await fixture.whenStable();
    const page: HTMLElement = fixture.nativeElement;
    const click = async (name: string) => {
      [...page.querySelectorAll('button')].find((b) => b.textContent!.trim() === name)!.click();
      await fixture.whenStable();
    };
    return { page, fixture, get, post, click, text: page.textContent!.replace(/\s+/g, ' ') };
  }

  it.each([
    ['there are no sources', {}, [], [], 'Nothing to look through yet', true],
    ['the sources had nothing', {}, ['feed'], [], 'Your sources had nothing so far', true],
    ['no post fits', {}, ['directory'], [{}], 'No post from your sources is waiting', false],
    ['a search finds nothing', { q: 'rust' }, ['feed'], [{}], 'Nothing says “rust”', false],
    ['no podcast fits', { kind: 'podcast' }, ['feed'], [{}], 'under “Podcasts”', false],
  ])('says what to do next when %s', async (_, inputs, kinds, items, expected, directory) => {
    const answers = {
      '/sources': { items: kinds.map((kind) => ({ kind, productId: 'mine' })) },
      '/signals': { items },
    };
    const list = { tab: 'opportunities', status: 'active', ...inputs };
    const { text } = await show(NoMatches, list, answers);
    expect(text).toContain(expected);
    expect(text.includes('Use the starter directory')).toBe(directory);
  });

  it.each([
    ['admin', 'Start with the starter directory'],
    ['member', 'Add something you found, or ask an admin'],
    ['viewer', 'Ask an admin of this workspace to connect a source'],
  ])('says to a %s how the first source is added', async (role, expected) => {
    const { text } = await show(SourcesPage, {}, {}, role);
    expect(text).toContain('No sources for Mine yet');
    expect(text).toContain(expected);
  });

  it('offers feeds that fit and those of a tag, and only fills in the form', async () => {
    const answers = {
      '/sources/suggestions': [{ title: 'Money', text: 'Taxes.', feed: 'https://a.example/feed' }],
    };
    const { page, text, fixture } = await show(FindFeed, { productId: 'mine' }, answers);
    expect(text).toContain('Suggested for Mine');
    const chosen: Feed[] = [];
    fixture.componentInstance.chosen.subscribe((feed) => chosen.push(feed));
    page.querySelector<HTMLButtonElement>('li button')!.click();
    fixture.componentInstance.tag.set(' #Small Business ');
    fixture.componentInstance.follow();
    fixture.componentInstance.site.set(tagged.findIndex((s) => s.name === 'Mastodon'));
    fixture.componentInstance.follow();
    fixture.componentInstance.tag.set('?&');
    fixture.componentInstance.follow();
    expect(chosen.map((c) => c.feed)).toEqual([
      'https://a.example/feed',
      'https://stackoverflow.com/feeds/tag?tagnames=small-business&sort=newest',
      'https://mastodon.social/tags/smallbusiness.rss',
    ]);
  });

  const match = {
    id: 'one',
    productId: 'mine',
    title: 'Call for talks',
    text: 'Python developers',
    url: 'https://a.example',
    status: 'qualified',
    recommendation: 'act',
    signalCount: 1,
    signals: [],
    history: [],
  };

  it('keeps the usual decisions in reach and the others in a menu', async () => {
    const answers = {
      '/opportunities/one': { ...match, deadline: '2027-03-01' },
    };
    const { page, text } = await show(Review, { id: 'one' }, answers);
    const buttons = [...page.querySelectorAll('button')].map((b) => b.textContent!.trim());
    expect(text).toContain('Draft action');
    expect(buttons).toEqual(expect.arrayContaining(['Snooze', 'Dismiss', 'More']));
    expect(buttons).not.toContain('Merge');
    expect(text).toContain('time zone not confirmed');
  });

  it('shows what was done about a match and what came of it', async () => {
    const work = { id: 'a', productId: 'mine', title: 'Gave a talk', status: 'completed' };
    const answers = {
      '/opportunities/one': { ...match, progress: 'done' },
      '/contacts': { items: [{ id: 'g', name: 'Grace', stage: 'interested' }] },
      '/actions': { items: [{ ...work, evidence: 'Forty people came.' }] },
      '/outcomes': {
        items: [
          { id: 'o', actionId: 'a', kind: 'reply', count: 3, occurredAt: '2026-12-01T12:00:00Z' },
        ],
      },
    };
    const { text } = await show(Review, { id: 'one' }, answers);
    expect(text).toContain('Forty people came.');
    expect(text).toContain('3 replies');
    expect(text).toContain('Draft another action');
    expect(text).toContain('People you met hereGrace');
  });

  it('offers contacts for a match of a real product only', async () => {
    const met = 'People you met here';
    expect((await show(Review, { id: 'one' }, { '/opportunities/one': match })).text).toContain(
      met
    );
    TestBed.resetTestingModule();
    const answers = { '/opportunities/one': { ...match, productId: 'sample' } };
    expect((await show(Review, { id: 'one' }, answers)).text).not.toContain(met);
  });

  it('gives a match to someone in the workspace', async () => {
    const answers = {
      '/opportunities/one': { ...match, revision: 4, ownerId: 'gone' },
    };
    const { page, post, click, fixture, text } = await show(Review, { id: 'one' }, answers);
    expect(text).toContain('Assigned to a former member');
    await click('More');
    await click('Assign');
    const owner = page.querySelector<HTMLSelectElement>('select[name="owner"]')!;
    expect([...owner.options].map((o) => o.text)).toEqual([
      'Nobody',
      'Ada (you)',
      'Ben',
      'A former member',
    ]);
    owner.selectedIndex = 2;
    owner.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    await click('Save decision');
    expect(post).toHaveBeenCalledExactlyOnceWith(
      '/opportunities/one/review',
      expect.objectContaining({ revision: 4, decision: 'assign', ownerId: 'ben' }),
      expect.anything()
    );
  });

  it('plans to look at a missed call again next year', async () => {
    const answers = {
      '/opportunities/one': { ...match, deadline: '2026-12-01', progress: 'missed' },
    };
    const { page, post, click } = await show(Review, { id: 'one' }, answers);
    await click('Remind me next year');
    const [path, body] = post.mock.calls[0];
    expect(path).toBe('/actions');
    expect(body).toMatchObject({ title: 'Check the next dates of Call for talks', ownerId: 'ada' });
    expect(body).not.toHaveProperty('opportunityId');
    expect((body as { dueAt: string }).dueAt).toMatch(/^2027-09-02/);
    expect(page.textContent).not.toContain('Remind me next year');
  });

  it('lists each match once on Today, the urgent ones first', async () => {
    const fresh = { ...match, id: 'new', status: 'new', title: 'A new match' };
    const due = { ...match, id: 'due', title: 'Due in a week', deadline: '2026-12-29' };
    const waiting = { ...match, id: 'waiting', title: 'Waits for an action' };
    const { page } = await show(
      TodayPage,
      {},
      {
        '/opportunities?new': { items: [fresh] },
        '/opportunities?due': { items: [due] },
        '/opportunities?waiting': { items: [due, waiting] },
      }
    );
    const titles = [...page.querySelectorAll('h2')].map((h) => h.textContent!.trim());
    expect(titles).toEqual(
      expect.arrayContaining(['A new match', 'Due soon', 'Qualified, no action yet'])
    );
    expect(page.textContent!.match(/Due in a week/g)).toHaveLength(1);
  });

  it('shows on Today what is due first of theirs and of what nobody has', async () => {
    const task = { id: 'a', productId: 'mine', channel: 'manual', dueAt: '2026-12-01T12:00:00Z' };
    const tasks = [
      { ...task, title: 'Give a talk', status: 'uncertain', ownerId: 'ada' },
      { ...task, id: 'b', title: 'Answer them', status: 'ready' },
    ];
    const person = {
      id: 'g',
      productId: 'mine',
      name: 'Grace',
      followUpAt: '2026-12-01T12:00:00Z',
    };
    const { get, text } = await show(
      TodayPage,
      {},
      {
        '/actions?todo': { items: tasks, nextCursor: 'more' },
        '/contacts': {
          items: [
            person,
            { ...person, id: 'l', name: 'Linus', followUpAt: '2999-01-01T00:00:00Z' },
          ],
        },
      }
    );
    const asked = get.mock.calls.filter(([path]) => path === '/actions');
    expect(asked).toEqual([['/actions', { productId: 'mine', status: 'todo', limit: 5 }]]);
    expect(text).toMatch(/Mine · Check delivery Give a talk/);
    expect(text).toMatch(/Mine · Ready to act · Unassigned Answer them/);
    expect(text).toContain('Grace');
    expect(text).not.toContain('Linus');
  });

  it('goes on after the first results in Explore', async () => {
    const { get, page, text, click } = await show(
      ExplorePage,
      {},
      { '/opportunities?active': { items: [match], nextCursor: 'next' } }
    );
    expect(text).toContain('1+ results');
    get.mockResolvedValueOnce({ items: [{ ...match, id: 'two', title: 'Another call' }] });
    await click('Load more');
    expect(get.mock.lastCall![1]).toMatchObject({ status: 'active', cursor: 'next' });
    expect(page.querySelectorAll('.result')).toHaveLength(2);
    expect(page.textContent).toContain('2 results');
    expect(page.querySelector('app-load-more button')).toBeNull();
  });
});
