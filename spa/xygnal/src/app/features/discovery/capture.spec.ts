import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { provideTestApp } from '@jagveerllc/platform/testing';
import { Workspaces } from '@jagveerllc/platform/shell';
import { bookmarklet, captureGuard } from './capture';

describe('saving a page', () => {
  async function capture(queryParams: Record<string, string>, slug: string | null = 'team') {
    TestBed.configureTestingModule({
      providers: [
        provideTestApp(),
        {
          provide: Workspaces,
          useValue: {
            home: '/',
            status: () => 'ready',
            homeSlug: () => slug,
            ensureLoaded: async () => undefined,
          },
        },
      ],
    });
    const route = { queryParams } as unknown as ActivatedRouteSnapshot;
    const target = await TestBed.runInInjectionContext(() =>
      captureGuard(route, {} as RouterStateSnapshot)
    );
    const { path, query } = {
      path: TestBed.inject(Router)
        .serializeUrl(target as UrlTree)
        .split('?')[0],
      query: (target as UrlTree).queryParams,
    };
    return { path, ...query };
  }

  it('fills in the form of the last workspace', async () => {
    const page = { title: 'A post', text: 'Selected', url: 'https://example.org/post' };
    expect(await capture(page)).toEqual({ path: '/w/team/sources', import: 'manual', ...page });
  });

  it('finds the address and the title that an app shares as text', async () => {
    expect(await capture({ text: 'Who shows a demo? https://example.org/post' })).toMatchObject({
      title: 'Who shows a demo?',
      text: '',
      url: 'https://example.org/post',
    });
  });

  it('cuts what is longer than the form takes', async () => {
    const page = await capture({ title: 'a'.repeat(301), text: 'b'.repeat(4001) });
    expect(page).toMatchObject({ title: 'a'.repeat(300), text: 'b'.repeat(4000) });
  });

  it('goes home while a new account has no workspace', async () => {
    expect(await capture({ title: 'A post' }, null)).toEqual({ path: '/' });
  });

  it('is a bookmark that sends the title, the address and the selection', () => {
    const open = vi.fn();
    const code = decodeURIComponent(bookmarklet('https://app.example.org').slice(11));
    new Function('open', 'document', 'location', 'getSelection', code)(
      open,
      { title: 'A & B' },
      { href: 'https://example.org/?a=1' },
      () => 'Selected'
    );
    expect(open).toHaveBeenCalledExactlyOnceWith(
      'https://app.example.org/capture?title=A+%26+B&url=https%3A%2F%2Fexample.org%2F%3Fa%3D1&text=Selected'
    );
  });
});
