import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Workspaces } from '@jagveerllc/platform/shell';
import { provideTestApp, testWorkspace } from '@jagveerllc/platform/testing';
import { Search } from './core/search';
import { ProductsShell } from './features/products/products-shell';
import { MainLayout } from './main-layout';

function open(workspace: Parameters<typeof testWorkspace>[0], component = MainLayout as never) {
  TestBed.configureTestingModule({
    imports: [component],
    providers: [provideTestApp(), provideRouter([{ path: '**', children: [] }])],
  });
  TestBed.inject(Workspaces).setWorkspaces([testWorkspace({ slug: 'acme', ...workspace })]);
  TestBed.inject(Workspaces).select('acme');
  return TestBed.createComponent<unknown>(component);
}

describe('The frame', () => {
  it('has the pages someone may open, and keeps the product they filter by', async () => {
    const fixture = open({ role: 'Admin' });
    await TestBed.inject(Router).navigateByUrl('/w/acme/today?productId=mine&id=record');
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    const links = () => [...element.querySelectorAll('nav[aria-label="Main"] a')];
    expect(links().map((link) => link.getAttribute('href'))).toEqual(
      ['today', 'explore', 'actions', 'campaigns', 'contacts'].map(
        (page) => `/w/acme/${page}?productId=mine`
      )
    );
    TestBed.inject(Workspaces).setWorkspaces([testWorkspace({ slug: 'acme', role: 'Member' })]);
    fixture.detectChanges();
    expect(links().map((link) => link.textContent?.trim())).not.toContain('Contacts');
  });

  it('finds matches, contacts, pages and what someone may add', async () => {
    const http = () => TestBed.inject(HttpTestingController);
    const search = async (role: 'Admin' | 'Viewer', query: string) => {
      TestBed.resetTestingModule();
      const fixture = open({ role });
      await TestBed.inject(Router).navigateByUrl('/w/acme/today?productId=mine');
      const found: Parameters<Search['groups']>[1] = {};
      const { matches, contacts } = TestBed.inject(Search).find(query);
      matches.subscribe((items) => (found.matches = items));
      contacts.subscribe((items) => (found.contacts = items));
      const asked = (path: string) =>
        http().match((request) => request.url === `/api/workspaces/acme/${path}`);
      asked('opportunities').forEach((request) => {
        expect(request.request.params.get('q')).toBe(query);
        request.flush({ items: [{ id: 'm', title: 'A call for talks' }] });
      });
      asked('contacts').forEach((request) =>
        request.flush({ items: [{ id: 'c', name: 'Grace', source: 'Conference' }] })
      );
      http().verify();
      fixture.destroy();
      return TestBed.inject(Search)
        .groups(query, found)
        .flatMap((group) => group.items);
    };
    const admin = await search('Admin', 'call');
    expect(admin.map((item) => item.label)).toEqual(['A call for talks', 'Grace']);
    expect(admin[0].queryParams).toEqual({ productId: null, id: 'm' });
    const feed = (await search('Admin', 'feed')).at(-1)!;
    expect([feed.label, feed.link, feed.queryParams]).toEqual([
      'Follow a feed',
      ['/w', 'acme', 'sources'],
      { productId: 'mine', import: 'feed' },
    ]);
    expect((await search('Viewer', 'new')).map((item) => item.label)).toEqual(['A call for talks']);
  });

  it('asks for no products when the plan doesn’t include Xygnal', () => {
    const fixture = open({ entitlements: { included: false } }, ProductsShell as never);
    fixture.detectChanges();
    const element: HTMLElement = fixture.nativeElement;
    expect(element.querySelector('[data-testid="not-included"]')).not.toBeNull();
    expect(element.textContent).not.toContain('Loading products');
  });
});
