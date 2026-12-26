import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';
import { signIn } from '../lib/session.ts';

// axe on every page with something on it, in both themes. Serious and critical findings fail.
for (const theme of ['Dark', 'Light']) {
  test(`every page is accessible in the ${theme.toLowerCase()} theme`, async ({ page }) => {
    test.setTimeout(90_000);
    const workspace = await signIn(page);
    await page.goto('/settings');
    await page.getByLabel('Theme').selectOption({ label: theme });
    await expect(page.getByTestId('setting-theme')).toBeEnabled();
    const { id: productId } = await workspace.post('/products', {
      name: 'Sandbox', audience: 'Python developers', problem: 'Publishing a game', goal: 'Publish a first game', url: 'https://example.org',
    });
    await workspace.post('/sources', { productId, kind: 'directory' });
    const campaign = await workspace.post('/campaigns', { productId, name: 'Launch', goal: 'Submit a game' });
    const action = await workspace.post('/actions', {
      productId, title: 'Give a talk', body: 'Bring a demo', channel: 'manual', campaignId: campaign.id, currency: 'USD',
    });
    const planned = await workspace.post('/actions', { productId, title: 'Record a demo', channel: 'manual', campaignId: campaign.id, currency: 'USD' });
    await workspace.post(`/actions/${action.id}/complete`, { revision: action.revision, minutes: 40 });
    await workspace.post('/products', { name: 'Workshop', audience: 'Teachers', problem: 'Finding a venue', goal: 'Book a room', url: '' });
    const contact = await workspace.post('/contacts', { productId, name: 'Alex', email: 'alex@example.org', source: 'Form', stage: 'interested' });
    await workspace.post('/outcomes', { actionId: action.id, kind: 'reply', count: 3, idempotencyKey: crypto.randomUUID() });

    const paths = [
      '/today', '/explore', '/sources', '/settings', '/settings/products', '/settings/connections',
      '/settings/channel', '/settings/plan', '/settings/export', '/actions', '/actions?new=true', `/actions?actionId=${action.id}`,
      `/actions?actionId=${planned.id}`, '/campaigns/report',
      '/contacts', `/contacts?contactId=${contact.id}`, `/campaigns?campaignId=${campaign.id}`, '/explore?status=due', '/explore?q=nothing',
    ];
    const audit = async (label: string) => {
      await expect(page.locator('main h1').first()).toBeVisible();
      await expect(page.getByText(/^Loading/)).toHaveCount(0);
      // Dialogs fade in: colours count once that is over.
      await page.evaluate(() => Promise.allSettled(document.getAnimations().map((animation) => animation.finished)));
      const { violations } = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa']).analyze();
      const found = violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')
        .map((v) => `${v.id}: ${v.nodes.map((node) => node.target.join(' ')).join(', ')}`);
      expect.soft(found, label).toEqual([]);
    };
    for (const path of paths) {
      await page.goto(`/w/${workspace.slug}${path}`);
      await audit(path);
    }

    await page.goto(`/w/${workspace.slug}/explore`);
    await page.locator('button.result').first().click();
    await page.getByRole('button', { name: 'More', exact: true }).click();
    await audit('an open match');
    await page.goto(`/w/${workspace.slug}/today`);
    await expect(page.getByRole('button', { name: 'Search and commands' })).toBeVisible();
    await page.keyboard.press('Control+k');
    await page.getByRole('combobox', { name: 'Search and commands' }).fill('alex');
    await expect(page.getByRole('option', { name: 'Alex' })).toBeVisible();
    await audit('the search box');
    await page.keyboard.press('Enter');
    await expect(page.getByRole('heading', { name: 'Alex' })).toBeVisible();
    for (const path of ['/settings', '/settings/api-keys', '/connect']) {
      await page.goto(path);
      await audit(path);
    }
    await page.goto(`/w/${workspace.slug}/contacts`);
    await page.getByRole('button', { name: 'Import a file' }).click();
    await page.getByText('Map columns').click();
    await audit('a file of contacts');
    await page.goto(`/w/${workspace.slug}/actions`);
    await page.getByRole('button', { name: 'Calendar', exact: true }).click();
    await page.getByRole('button', { name: 'Make an address' }).click();
    await audit('the calendar address');
    await page.goto(`/w/${workspace.slug}/campaigns?campaignId=${campaign.id}`);
    await page.getByRole('button', { name: 'Plan a launch' }).click();
    await expect(page.getByText('Places to launch', { exact: false }).first()).toBeVisible();
    await audit('a launch plan');
    await page.goto(`/w/${workspace.slug}/settings/products`);
    await page.getByRole('button', { name: 'Delete Sandbox' }).click();
    await audit('the dialog that deletes a product');
  });
}
