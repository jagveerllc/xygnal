import { errorMessage, problemCode } from '@jagveerllc/platform/http';

/**
 * What a form says when saving failed. When someone else changed the record since it was opened, `latest` fetches it and
 * `rebase` takes over its revision: what was typed stays, and saving again replaces the other version. A decision about a
 * record says something else, in `changed`.
 */
export async function saveError<T extends { revision: number }>(
  error: unknown,
  opened?: {
    revision: number;
    latest: () => Promise<T>;
    rebase: (latest: T) => void;
    changed?: string;
  }
): Promise<string> {
  if (opened && problemCode(error) === 'conflict') {
    const latest = await opened.latest().catch(() => null);
    if (latest && latest.revision !== opened.revision) {
      opened.rebase(latest);
      return (
        opened.changed ??
        'Someone else changed this while you were working. What you typed is still here: save again to replace their version.'
      );
    }
  }
  return errorMessage(error);
}
