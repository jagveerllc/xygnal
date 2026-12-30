import { HttpErrorResponse } from '@angular/common/http';
import { computed, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Workspaces } from '@jagveerllc/platform/shell';
import { provideTestApp } from '@jagveerllc/platform/testing';
import { withAi } from '@/core/testing';
import { Portfolio, Product } from '@/portfolio';
import { ProductsPage } from './products.page';

const helium = {
  id: 'gemini-helium',
  name: 'Gemini Helium',
  usageMultiplier: 1,
  default: true,
  maxCostUsd: 0.872,
  draftCostUsd: 0.0244,
};
const matching = { dailyPosts: 1000, thousandPostsUsd: 0.324 };
const product = (id: string, name: string, isSample = false): Product => ({
  id,
  name,
  url: '',
  audience: 'Builders',
  problem: 'Finding people',
  exclusions: '',
  goal: 'Signups',
  rule: '',
  kit: '',
  isSample,
  revision: 3,
  wordsOnly: false,
});

function setup(
  admin = true,
  ai: object | null = null,
  own: Partial<Product> = {},
  models: object[] = [],
  kind = 'Personal'
) {
  const products = signal([
    { ...product('mine', 'Acme Tools'), ...own },
    product('sample', 'Example', true),
  ]);
  const put = vi.fn(async (_: string, body: object) => ({ ...products()[0], ...body }));
  const post = vi.fn<(path: string, body: object) => Promise<unknown>>();
  const remove = vi.fn<(path: string, options?: object) => Promise<void>>(async () => undefined);
  const reload = vi.fn(async () => products.set(products().filter((p) => p.id !== 'mine')));
  const select = vi.fn();
  TestBed.configureTestingModule({
    imports: [ProductsPage],
    providers: [
      provideTestApp({
        config: { settings: { ai: { provider: 'Google Gemini', models, matching: ai } } },
      }),
      {
        provide: Portfolio,
        useValue: {
          products,
          productId: computed(() => 'mine'),
          base: () => '/api/workspaces/acme',
          link: (path: string) => ['/w', 'acme', ...path.split('/')],
          delete: remove,
          put,
          post,
          reload,
          select,
          workspace: {
            current: () => ({
              name: 'Acme',
              kind,
              entitlements: {
                tier: 'free',
                limits: { products: 1, sources: 5, source_interval_hours: 24, contacts: 2500 },
              },
            }),
            role: () => (admin ? 'Owner' : 'Member'),
            canEdit: () => true,
            canManage: () => admin,
            accountUrl: (key: string) => 'https://account.example.com/' + key,
          },
        },
      },
    ],
  });
  if (models.length) withAi(TestBed.inject(Workspaces));
  const fixture = TestBed.createComponent(ProductsPage);
  fixture.detectChanges();
  const element: HTMLElement = fixture.nativeElement;
  const button = (name: string) =>
    [...element.querySelectorAll('button')].find(
      (b) => b.textContent?.replace(/\s+/g, ' ').trim() === name
    );
  return { fixture, element, button, put, post, remove, reload, select };
}

describe('ProductsPage', () => {
  it('deletes a product only after its name is typed', async () => {
    const { fixture, element, button, remove, reload, select } = setup();
    button('Delete Acme Tools')!.click();
    fixture.detectChanges();
    const dialog = element.querySelector<HTMLElement>('[role="dialog"]')!;
    expect(dialog.textContent).toContain('This can’t be undone');
    const submit = dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!;
    const input = dialog.querySelector('input')!;
    const type = async (value: string) => {
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    await type('Acme');
    expect(submit.disabled).toBe(true);
    await type('Acme Tools');
    expect(submit.disabled).toBe(false);
    submit.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(remove).toHaveBeenCalledExactlyOnceWith('/products/mine?revision=3', expect.anything());
    expect(select).toHaveBeenCalledWith('');
    expect(reload).toHaveBeenCalled();
    expect(element.querySelector('[role="dialog"]')).toBeNull();
    expect(element.textContent).not.toContain('Acme Tools');
  });

  it('keeps the product and the dialog when the server refuses', async () => {
    const { fixture, element, button, remove, reload } = setup();
    remove.mockRejectedValueOnce(
      new HttpErrorResponse({ status: 409, error: { detail: 'A research question is running.' } })
    );
    button('Delete Acme Tools')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    const input = element.querySelector<HTMLInputElement>('[role="dialog"] input')!;
    input.value = 'Acme Tools';
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    element.querySelector<HTMLButtonElement>('[role="dialog"] [type="submit"]')!.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(reload).not.toHaveBeenCalled();
    expect(element.querySelector('[role="dialog"] [role="alert"]')!.textContent).toContain(
      'A research question is running.'
    );
  });

  it('offers no delete to people who can’t, or for samples', () => {
    const { button } = setup(false);
    expect(button('Edit Acme Tools')).toBeDefined();
    expect(button('Delete Acme Tools')).toBeUndefined();
    expect(button('Delete Example')).toBeUndefined();
  });

  it('asks whether AI may pick the posts, with what it sends and costs', async () => {
    const { fixture, element, button, put } = setup(true, matching);
    button('Edit Acme Tools')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    const box = element.querySelector<HTMLInputElement>('input[name="ai"]')!;
    expect(box.checked).toBe(true);
    expect(box.closest('label')!.textContent).toMatch(
      /to\s+Google Gemini\. About \$0\.33 of this workspace’s usage/
    );
    box.click();
    fixture.detectChanges();
    button('Save changes')!.click();
    await fixture.whenStable();
    expect(put).toHaveBeenCalledWith(
      '/products/mine',
      expect.objectContaining({ wordsOnly: true, revision: 3 }),
      expect.anything()
    );
  });

  it('says why AI matching waits, but only where it is on', () => {
    const own = { matchProblem: 'usage-limit' };
    const { element } = setup(true, matching, own);
    const notice = element.querySelector('app-matching-notice .notice')!;
    expect(notice.textContent).toContain('until this workspace has usage again');
    expect([...notice.querySelectorAll('a')].map((a) => a.textContent)).toEqual([
      'View usage',
      'Upgrade',
    ]);
    TestBed.resetTestingModule();
    const off = setup(true, null, own);
    expect(off.element.querySelector('app-matching-notice .notice')).toBeNull();
    off.button('Edit Acme Tools')!.click();
    off.fixture.detectChanges();
    expect(off.element.querySelector('input[name="ai"]')).toBeNull();
  });

  it('discards a website profile when the address changed during the request', async () => {
    const { fixture, element, button, post } = setup(true, matching, {}, [helium]);
    button('Add product')!.click();
    await fixture.whenStable();
    const url = element.querySelector<HTMLInputElement>('form [name="url"]')!;
    url.value = 'https://first.example';
    url.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    post.mockResolvedValueOnce(product('first', 'First website'));
    button('Fill in from the website')!.click();
    url.value = 'https://second.example';
    url.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(element.querySelector<HTMLInputElement>('form [name="name"]')!.value).toBe('');
    expect(element.textContent).toContain('The website changed');
  });

  it('fills in what is still empty from the website', async () => {
    const { fixture, element, button, post } = setup(true, matching, {}, [helium]);
    button('Add product')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    const field = (name: string) =>
      element.querySelector<HTMLInputElement>(`form [name="${name}"]`)!;
    const type = (name: string, value: string) => {
      field(name).value = value;
      field(name).dispatchEvent(new Event('input'));
    };
    expect(button('Fill in from the website')!.disabled).toBe(true);
    type('url', 'https://billsy.example');
    type('audience', 'Bookkeepers');
    await fixture.whenStable();
    expect(element.textContent).toContain('Up to $0.03 of this workspace’s usage');
    const found = {
      name: 'Billsy',
      audience: 'Freelancers',
      problem: 'Late invoices',
      goal: 'Pay',
    };
    post.mockResolvedValueOnce(found);
    button('Fill in from the website')!.click();
    await fixture.whenStable();
    expect(post).toHaveBeenCalledExactlyOnceWith('/products/draft', {
      url: 'https://billsy.example',
      model: null,
    });
    expect(['name', 'audience', 'problem', 'goal'].map((name) => field(name).value)).toEqual([
      'Billsy',
      'Bookkeepers',
      'Late invoices',
      'Pay',
    ]);
    expect(element.textContent).toContain('Check what AI wrote');
    type('rule', ' Only questions ');
    type('kit', 'Made by two people');
    await fixture.whenStable();
    post.mockResolvedValueOnce(product('new', 'Billsy'));
    button('Add product')!.click();
    await fixture.whenStable();
    expect(post.mock.lastCall![1]).toMatchObject({
      rule: 'Only questions',
      kit: 'Made by two people',
    });
  });
});
