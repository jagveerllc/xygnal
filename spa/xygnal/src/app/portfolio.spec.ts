import { HttpTestingController } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of } from 'rxjs';
import { Workspaces } from '@jagveerllc/platform/shell';
import { provideTestApp, testWorkspace } from '@jagveerllc/platform/testing';
import { Portfolio } from './portfolio';

describe('Portfolio', () => {
  const url = '/api/workspaces/acme/things';
  function open(queryParams: Record<string, string> = {}) {
    const queryParamMap = of(convertToParamMap(queryParams));
    const route = { queryParamMap, snapshot: { queryParams } };
    TestBed.configureTestingModule({
      providers: [provideTestApp(), Portfolio, { provide: ActivatedRoute, useValue: route }],
    });
    TestBed.inject(Workspaces).setWorkspaces([testWorkspace({ slug: 'acme' })]);
    TestBed.inject(Workspaces).select('acme');
    const http = TestBed.inject(HttpTestingController);
    /** Answers the one open request with these ids and returns what it asked. */
    const answer = async (ids: string[], nextCursor: string | null = null) => {
      const { request, flush } = await vi.waitFor(() => {
        const found = http.expectOne((r) => r.url === url);
        return { request: found.request, flush: found.flush.bind(found) };
      });
      flush({ items: ids.map((id) => ({ id })), nextCursor });
      await Promise.resolve();
      return Object.fromEntries(request.params.keys().map((key) => [key, request.params.get(key)]));
    };
    return { portfolio: TestBed.inject(Portfolio), http, answer };
  }

  it('reads every page of a list that is needed whole', async () => {
    const { portfolio, answer } = open();
    const all = portfolio.all<{ id: string }>('/things', { productId: 'p' });
    expect(await answer(['a', 'b'], 'next')).toEqual({ productId: 'p', limit: '100' });
    expect(await answer(['c'])).toEqual({ productId: 'p', limit: '100', cursor: 'next' });
    expect((await all).map((item) => item.id)).toEqual(['a', 'b', 'c']);
  });

  it('goes on with a list, starts over for another question and keeps the place on a refresh', async () => {
    const { portfolio, http, answer } = open();
    const q = signal<string | null>('one');
    const list = TestBed.runInInjectionContext(() =>
      portfolio.pages<{ id: string }>(
        () => (q() == null ? null : ['/things', { q: q() }]),
        ['thing', 'things']
      )
    );
    const shown = (ids: string[]) =>
      vi.waitFor(() => expect(list.items().map((item) => item.id)).toEqual(ids));
    TestBed.tick();
    expect(await answer(['a'], 'next')).toEqual({ q: 'one' });
    await shown(['a']);
    void list.more();
    expect(await answer(['b'])).toEqual({ q: 'one', cursor: 'next' });
    await shown(['a', 'b']);

    const refreshed = list.refresh();
    await answer(['new', 'a'], 'later');
    expect(await answer(['b'])).toEqual({ q: 'one', cursor: 'later' });
    await refreshed;
    await shown(['new', 'a', 'b']);

    q.set('two');
    TestBed.tick();
    expect(list.items()).toEqual([]);
    expect(await answer(['z'])).toEqual({ q: 'two' });
    await shown(['z']);
    q.set(null);
    TestBed.tick();
    expect([list.items(), list.loading()]).toEqual([[], false]);
    http.verify();
  });

  it('keeps the filters when another product is chosen, not the open record', async () => {
    const filters = { tab: 'opportunities', q: 'talks', status: 'due', kind: 'event' };
    const { portfolio } = open({ ...filters, productId: 'one', id: 'record' });
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await portfolio.select('two');
    expect(navigate.mock.lastCall![1]!.queryParams).toEqual({ ...filters, productId: 'two' });
  });
});
