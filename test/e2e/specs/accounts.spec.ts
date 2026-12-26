import { expect, test } from '@playwright/test';
import { fits, watch } from '../lib/page.ts';
import { accounts, signIn } from '../lib/session.ts';

// What the app does with people, Teams and plans from Accounts. The shared packages test the rest.
for (const width of [1440, 360]) {
  test(`switch to a Team, to one without the app, and sign out everywhere at ${width} px`, async ({ page, context }) => {
    await page.setViewportSize({ width, height: 800 });
    const { username } = await accounts(page.request, 'POST', '/people', {});
    const team = (name: string) =>
      accounts(page.request, 'POST', '/teams', { name, slug: `${username}-${name.toLowerCase()}`, owner: username });
    const [crew, guests] = [await team('Crew'), await team('Guests')];
    await accounts(page.request, 'PATCH', `/workspaces/${guests.id}`, { included: false });
    await signIn(page, username);
    const done = watch(page);
    const firstProduct = page.getByText('Add your first product', { exact: true });
    for (const [{ slug }, content] of [[crew, firstProduct], [guests, page.getByTestId('not-included')]] as const) {
      await page.getByTestId('workspace-switcher').first().click();
      await page.getByTestId(`switch-${slug}`).click();
      await page.waitForURL(`**/w/${slug}/today`);
      await expect(content).toBeVisible();
      await fits(page);
    }
    done();

    const other = await context.newPage();
    await other.goto(`/w/${username}/today`);
    await other.getByTestId('user-menu').click();
    await other.getByTestId('sign-out').click();
    await other.waitForURL(/\/signin/);
    await page.goto(`/w/${username}/today`);
    await page.waitForURL(/\/signin/);
  });
}
