import { computed, effect, signal, untracked } from '@angular/core';

/**
 * Loads data and follows the signals that `request` reads: a new address or product drops the old answer. `refresh()`
 * asks again and keeps what is on the page until the new answer is there, so a list doesn't lose its place.
 */
export function load<T>(request: () => Promise<T>) {
  const tick = signal(0);
  const result = signal<T | undefined>(undefined);
  const error = signal<unknown>(null);
  const busy = signal(false);
  let shown = 0;
  effect((cleanup) => {
    const refreshing = tick() !== shown;
    shown = tick();
    let active = true;
    cleanup(() => (active = false));
    busy.set(true);
    if (!refreshing) {
      error.set(null);
      result.set(undefined);
    }
    request().then(
      (data) => {
        if (!active) return;
        result.set(data);
        error.set(null);
        busy.set(false);
      },
      (cause: unknown) => {
        if (!active) return;
        error.set(cause ?? new Error());
        busy.set(false);
      }
    );
  });
  return {
    result: result.asReadonly(),
    /** Why the latest request failed. */
    error: error.asReadonly(),
    /** The first answer isn't there yet. */
    loading: computed(() => result() === undefined && !error()),
    /** A request is running, also a refresh. */
    busy: busy.asReadonly(),
    refresh: () => untracked(() => tick.update((x) => x + 1)),
    /** The answer of a write, which is newer than the one on the page. */
    set: (value: T) => result.set(value),
  };
}
