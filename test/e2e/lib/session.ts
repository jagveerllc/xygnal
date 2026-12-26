import { expect, type APIRequestContext, type Page } from '@playwright/test';
import { ACCOUNTS } from './env.ts';

/** One person's calls to one of their workspaces. */
export class Workspace {
  private readonly request: APIRequestContext;
  readonly token: string;
  readonly slug: string;

  constructor(request: APIRequestContext, token: string, slug: string) {
    this.request = request;
    this.token = token;
    this.slug = slug;
  }

  /** The JSON answer, or the status when `expected` says that the call should be refused. */
  async call(method: string, path: string, data?: unknown, options: { expected?: number; key?: string; token?: string } = {}) {
    const response = await this.request.fetch(path.startsWith('/api/') ? path : `/api/workspaces/${this.slug}${path}`, {
      method,
      data,
      headers: {
        Authorization: `Bearer ${options.token ?? this.token}`,
        ...(options.key && { 'Idempotency-Key': options.key }),
      },
    });
    const text = await response.text();
    const what = `${method} ${path}: ${response.status()} ${text.slice(0, 300)}`;
    if (options.expected) expect(response.status(), what).toBe(options.expected);
    else expect(response.ok(), what).toBe(true);
    return text ? JSON.parse(text) : null;
  }

  get = (path: string) => this.call('GET', path);
  post = (path: string, data: unknown) => this.call('POST', path, data);
}

type Person = { username: string; workspaces: { id: string; slug: string; kind: 'personal' | 'team' }[] };

/** What a person does in the account center: the stand-in's test API (its README lists the requests). */
export async function accounts(request: APIRequestContext, method: string, path: string, data?: object) {
  const response = await request.fetch(`${ACCOUNTS}/test${path}`, { method, data });
  const text = await response.text();
  expect(response.ok(), `Accounts: ${method} ${path}: ${response.status()} ${text}`).toBe(true);
  return text ? JSON.parse(text) : null;
}

/** A new person, without a browser. */
export async function newPerson(request: APIRequestContext): Promise<Workspace> {
  const { username }: Person = await accounts(request, 'POST', '/people', {});
  const { access_token } = await accounts(request, 'POST', `/people/${username}/tokens`);
  return new Workspace(request, access_token, username);
}

/** Signs a person in, a new one unless named, and stops on the first page of their Personal workspace. */
export async function signIn(page: Page, username?: string): Promise<Workspace> {
  username ??= ((await accounts(page.request, 'POST', '/people', {})) as Person).username;
  await page.goto('/');
  await page.getByTestId('sign-in').click();
  await page.getByLabel('Username').fill(username);
  const list = page.waitForRequest((r) => r.url().endsWith('/api/workspaces') && !!r.headers()['authorization']);
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  const token = (await list).headers()['authorization']!.replace('Bearer ', '');
  await page.waitForURL('**/w/*/today');
  return new Workspace(page.request, token, new URL(page.url()).pathname.split('/')[2]!);
}
