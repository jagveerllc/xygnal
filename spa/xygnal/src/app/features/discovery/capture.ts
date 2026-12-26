import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { Workspaces } from '@jagveerllc/platform/shell';

/** The `javascript:` address of a bookmark that sends the open page to `/capture`. */
export const bookmarklet = (origin: string) =>
  'javascript:' +
  encodeURIComponent(
    `void open(${JSON.stringify(origin + '/capture?')}+new URLSearchParams({` +
      `title:document.title.slice(0,300),url:location.href,text:String(getSelection()).slice(0,2000)}))`
  );

/**
 * For `/capture`, where the bookmark and a phone's share menu (`shareTo` in Program.cs) send a page: opens the last workspace's form
 * for a signal with it. Nothing is saved until the person says so.
 */
export const captureGuard: CanActivateFn = async (route) => {
  const workspaces = inject(Workspaces);
  const router = inject(Router);
  await workspaces.ensureLoaded();
  const slug = workspaces.status() === 'ready' ? workspaces.homeSlug() : null;
  if (!slug) return router.parseUrl(workspaces.home);
  let { title = '', text = '', url = '' } = route.queryParams as Record<string, string>;
  // Many apps share an address as text.
  const address = url ? null : /https?:\/\/\S+/.exec(text)?.[0];
  if (address) {
    url = address;
    text = text.replace(address, '').trim();
  }
  if (!title) [title, text] = [text.slice(0, 300), text.slice(300)];
  // As much as the form takes.
  title = title.slice(0, 300);
  text = text.slice(0, 4000);
  return router.createUrlTree(['/w', slug, 'sources'], {
    queryParams: { import: 'manual', title, text, url },
  });
};
