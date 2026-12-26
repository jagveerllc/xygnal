import { expect, type Page } from '@playwright/test';

/** Collects script errors and failed requests. Call the result at the end of a test. */
export function watch(page: Page): () => void {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(String(error)));
  page.on('response', (r) => r.status() >= 400 && errors.push(`${r.status()} ${new URL(r.url()).pathname}`));
  return () => expect(errors).toEqual([]);
}

export async function fits(page: Page) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), page.url()).toBe(true);
}

export const click = (page: Page, name: string) => page.getByRole('button', { name, exact: true }).click();
