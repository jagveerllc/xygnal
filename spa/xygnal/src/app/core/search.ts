import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { inlineErrors } from '@jagveerllc/platform/http';
import { PaletteGroup, PaletteItem, PaletteSource, rankBy } from '@jagveerllc/platform/palette';
import { Workspaces } from '@jagveerllc/platform/shell';
import { map, of } from 'rxjs';

interface Match {
  id: string;
  title: string;
}
interface Contact {
  id: string;
  name: string;
  source: string;
}
type Found = { matches: Match[]; contacts: Contact[] };

/** What the search box finds besides the menu's pages and the settings: matches, contacts, the other pages and what someone can add. */
@Injectable({ providedIn: 'root' })
export class Search implements PaletteSource<Found> {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly workspaces = inject(Workspaces);

  find(q: string) {
    const url = `/api/workspaces/${encodeURIComponent(this.workspaces.current()!.slug)}`;
    const items = <T>(path: string) =>
      this.http
        .get<{ items: T[] }>(url + path, { params: { q, limit: 6 }, ...inlineErrors() })
        .pipe(map((page) => page.items));
    return {
      matches: items<Match>('/opportunities'),
      contacts: this.workspaces.canManage() ? items<Contact>('/contacts') : of<Contact[]>([]),
    };
  }

  groups(query: string, found: Partial<Found> | null): PaletteGroup[] {
    const workspace = this.workspaces.current();
    if (!workspace?.entitlements.included) return [];
    const productId = this.route.snapshot.queryParamMap.get('productId');
    const item = (label: string, page: string, queryParams = {}, detail?: string): PaletteItem => ({
      key: page + ':' + label,
      label,
      detail,
      link: ['/w', workspace.slug, ...page.split('/')],
      queryParams: { productId, ...queryParams },
    });
    const byName = (items: PaletteItem[]) => rankBy(items, (entry) => entry.label, query);
    const edit = this.workspaces.canEdit();
    const manage = this.workspaces.canManage();
    return [
      {
        name: 'Matches',
        items: (found?.matches ?? []).map((match) => ({
          ...item(match.title, 'explore', { productId: null, id: match.id }),
          key: match.id,
        })),
      },
      {
        name: 'Contacts',
        items: (found?.contacts ?? []).map((contact) => ({
          ...item(
            contact.name,
            'contacts',
            { productId: null, contactId: contact.id },
            contact.source
          ),
          key: contact.id,
        })),
      },
      {
        name: 'Add',
        items: byName([
          ...(edit
            ? [
                item('Add a signal', 'sources', { import: 'manual' }),
                item('New action', 'actions', { new: true }),
              ]
            : []),
          ...(manage
            ? [
                item('Follow a feed', 'sources', { import: 'feed' }),
                item('New contact', 'contacts', { new: true }),
              ]
            : []),
        ]),
      },
      {
        name: 'More pages',
        last: true,
        items: byName([item('Sources', 'sources'), item('Report', 'campaigns/report')]),
      },
    ];
  }
}
