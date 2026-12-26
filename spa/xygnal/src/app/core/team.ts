import { computed, signal } from '@angular/core';

/** Someone who can take on a match, an action or, as an admin, a contact. */
export interface Member {
  id: string;
  name: string;
  me: boolean;
  admin: boolean;
}

/** The people of a workspace, for everything that can have an owner. */
export class Team {
  readonly members = signal<Member[]>([]);
  readonly me = computed(() => this.members().find((m) => m.me)?.id ?? null);
  /** There is nobody to give something to, so an owner says nothing. */
  readonly alone = computed(() => this.members().length < 2);

  /** Whose it is, in words. */
  owner(id?: string | null) {
    if (!id) return 'Unassigned';
    if (id === this.me()) return 'Assigned to you';
    return 'Assigned to ' + (this.members().find((m) => m.id === id)?.name ?? 'a former member');
  }

  /** Who can have it, with the present owner even when they left. */
  choices(present?: string | null, admins = false): { id: string; name: string }[] {
    const list = this.members()
      .filter((m) => m.admin || !admins || m.id === present)
      .map((m) => ({ id: m.id, name: m.me ? m.name + ' (you)' : m.name }));
    return !present || list.some((m) => m.id === present)
      ? list
      : [...list, { id: present, name: 'A former member' }];
  }
}
