import { expect, test } from '@playwright/test';
import { click, fits, watch } from '../lib/page.ts';
import { signIn } from '../lib/session.ts';

for (const width of [1440, 390]) {
  test(`campaign link, contact, opt-out and erasure at ${width} px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 860 });
    const workspace = await signIn(page);
    const done = watch(page);
    const base = `/w/${workspace.slug}`;
    await workspace.post('/products', {
      name: 'Sandbox', audience: 'Developers', problem: 'Publishing a game', goal: 'Publish a first game', url: 'https://example.org',
    });
    await page.goto(`${base}/campaigns`);
    await click(page, 'New campaign');
    await page.getByLabel('Campaign name').fill('Launch event');
    await page.getByLabel('What should people do?').fill('Submit a game');
    await click(page, 'Save campaign');
    await click(page, 'Get link');
    await expect(page.getByTestId('campaign-link-value')).toHaveValue(/^https:\/\/example\.org\/\?xygnal=/);
    await fits(page);

    // Consent belongs to one product and one address.
    const other = await workspace.post('/products', {
      name: 'Workshop', audience: 'Teachers', problem: 'Finding a venue', goal: 'Book a room', url: 'https://example.net',
    });
    await page.goto(`${base}/contacts`);
    await click(page, 'Add contact');
    await page.getByLabel('Name', { exact: true }).fill('Alex');
    await page.getByLabel('Email', { exact: true }).fill('alex@example.org');
    await page.getByPlaceholder('e.g. Workshop registration form').fill('Workshop');
    await page.locator('[name=followUpAt]').fill('2025-01-01T10:30');
    const consent = page.getByRole('checkbox');
    const proof = page.getByLabel('When and how did they opt in?');
    await consent.check();
    await proof.fill('Initial product only');
    await page.locator('select[name=product]').selectOption(other.id);
    await expect(consent).not.toBeChecked();
    await consent.check();
    await expect(proof).toHaveValue('');
    await page.getByLabel('Email', { exact: true }).fill('alex2@example.org');
    await expect(consent).not.toBeChecked();
    await consent.check();
    await proof.fill('Workshop registration');
    await click(page, 'Save contact');
    await expect(page.getByText('Opted in', { exact: true }).filter({ visible: true })).toBeVisible();
    await fits(page);

    await page.goto(`${base}/today`);
    await page.getByRole('link', { name: 'Alex' }).click();
    await expect(page.getByRole('heading', { name: 'Contact history' })).toBeVisible();
    await expect(page.getByText('alex2@example.org').filter({ visible: true })).toBeVisible();
    await page.getByLabel('New note').fill('Follow up in July.');
    await click(page, 'Add note');
    await expect(page.getByText('Follow up in July.', { exact: true })).toBeVisible();
    await click(page, 'Record opt-out');
    await page.getByLabel('Reason for withdrawal').fill('Requested by recipient');
    await click(page, 'Confirm opt-out');
    await expect(page.getByText('No permission', { exact: true }).filter({ visible: true })).toBeVisible();
    await click(page, 'Erase');
    await click(page, 'Erase contact');
    await expect(page.getByText('No contacts yet', { exact: true })).toBeVisible();
    expect(page.url()).not.toContain('contactId=');
    done();
  });
}

test('a launch becomes a plan, and a report says what came of it', async ({ page }) => {
  const workspace = await signIn(page);
  const done = watch(page);
  const base = `/w/${workspace.slug}`;
  const { id: productId } = await workspace.post('/products', {
    name: 'Sandbox', audience: 'indie hackers and web developers', problem: 'launching a new product', goal: 'Sign up', url: 'https://example.org',
  });
  await workspace.post('/sources', { productId, kind: 'directory' });
  await workspace.post('/campaigns', { productId, name: 'Version 1', goal: 'Sign up' });
  await page.goto(`${base}/campaigns`);
  await page.getByLabel('Campaign', { exact: true }).selectOption({ label: 'Sandbox · Version 1' });
  await click(page, 'Plan a launch');
  const day = new Date();
  day.setFullYear(day.getFullYear() + 1);
  await page.getByLabel('Launch day').fill(day.toISOString().slice(0, 10));
  const sites = page.getByRole('group', { name: 'Places to launch' });
  for (const box of await page.getByRole('checkbox').all()) await box.uncheck();
  await sites.getByRole('checkbox').first().check();
  await click(page, 'Make the plan');
  const plan = page.getByRole('region', { name: 'Plan' });
  await expect(plan.getByRole('link')).toHaveCount(1);
  await expect(page.getByText('Launch on')).toBeVisible();

  await plan.getByRole('link').click();
  await page.getByLabel('Minutes it took (optional)').fill('90');
  await click(page, 'Mark as done');
  await expect(page.getByText('Took 1 h 30 min')).toBeVisible();
  await click(page, 'Record a result');
  await page.getByLabel('How many').fill('3');
  await click(page, 'Save result');
  await expect(page.getByRole('strong').filter({ hasText: '3 replies' })).toBeVisible();

  await page.goto(`${base}/campaigns`);
  await page.getByRole('link', { name: 'Report', exact: true }).click();
  await expect(page.getByRole('region', { name: 'What worked' }).getByRole('row', { name: 'Places to launch' })).toContainText('3 replies');
  const download = page.waitForEvent('download');
  await click(page, 'Download CSV');
  expect((await download).suggestedFilename()).toBe('report.csv');
  await fits(page);

  await page.goto(`${base}/settings/export`);
  const copy = page.waitForEvent('download');
  await click(page, 'Download ZIP');
  expect((await copy).suggestedFilename()).toMatch(new RegExp(`^${workspace.slug}-\\d{4}-\\d\\d-\\d\\d\\.zip$`));

  // Its action stays when the campaign goes, and an old link says what happened.
  await page.goto(`${base}/campaigns`);
  await page.getByLabel('Campaign', { exact: true }).selectOption({ label: 'Sandbox · Version 1' });
  await expect(page.getByRole('region', { name: 'Plan' })).toBeVisible();
  const link = page.url();
  await click(page, 'Delete');
  await click(page, 'Delete campaign');
  await expect(page.getByText('Campaign deleted.')).toBeVisible();
  await expect(page.getByRole('strong').filter({ hasText: '3 replies' })).toBeVisible();
  await page.goto(link);
  await expect(page.getByRole('heading', { name: 'This campaign isn’t here' })).toBeVisible();
  await page.getByRole('link', { name: 'All campaigns' }).click();
  await expect(page.getByLabel('Campaign', { exact: true })).toHaveValue('');
  done();
});

test('a long list goes on, and leaving a form asks once', async ({ page }) => {
  const workspace = await signIn(page);
  const done = watch(page);
  const base = `/w/${workspace.slug}`;
  const { id: productId } = await workspace.post('/products', {
    name: 'Sandbox', audience: 'Developers', problem: 'Publishing a game', goal: 'Publish a first game', url: 'https://example.org',
  });
  const people = Array.from({ length: 55 }, (_, i) => `Person ${i + 10},person${i}@example.org,Workshop`);
  await workspace.post('/contacts/import', { productId, preview: false, mapping: {}, data: ['name,email,source', ...people].join('\n') });
  await page.goto(`${base}/contacts`);
  const rows = page.getByRole('button', { name: /^P Person/ });
  await expect(rows).toHaveCount(50);
  await page.getByRole('button', { name: 'Load more' }).focus();
  await page.keyboard.press('Enter');
  await expect(rows).toHaveCount(55);
  await expect(page.getByRole('button', { name: 'Load more' })).toHaveCount(0);
  await expect(rows.nth(50)).toBeFocused();

  await page.goto(`${base}/contacts?new=true`);
  await page.getByLabel('Name', { exact: true }).fill('Alex');
  await click(page, 'Cancel');
  await click(page, 'Leave');
  await expect(rows.first()).toBeVisible();
  await expect(page.getByRole('alertdialog').or(page.getByRole('dialog'))).toHaveCount(0);
  expect(page.url()).not.toContain('new=true');
  done();
});
