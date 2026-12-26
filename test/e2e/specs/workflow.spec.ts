import { expect, test } from '@playwright/test';
import { click, fits, watch } from '../lib/page.ts';
import { signIn } from '../lib/session.ts';

// From a new account to a recorded result, on a desktop and on phones.
for (const width of [1440, 768, 390, 320]) {
  test(`product, match, action and result at ${width} px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 850 });
    const { slug } = await signIn(page);
    const done = watch(page);
    await expect(page.getByText('Add your first product', { exact: true })).toBeVisible();
    await fits(page);
    await page.getByPlaceholder('Example Arcade', { exact: true }).fill('Open Lab');
    await page.getByPlaceholder('Independent game developers').fill('Python developers');
    await page.locator('[name="problem"]').fill('Teaching Python with simulations');
    await page.locator('[name="goal"]').fill('Complete an exercise');
    await click(page, 'Continue to sources');
    await click(page, 'Find matches');
    await expect(page.locator('button.result').first()).toBeVisible();
    await fits(page);

    await page.getByRole('link', { name: 'Add a signal', exact: true }).first().click();
    await page.getByLabel('Signal title').fill('Looking for Python workshop demos?');
    await page.getByLabel('Observation', { exact: true }).fill('Python developers need simulation examples.');
    await click(page, 'Add signal');
    await page.getByRole('button', { name: 'Looking for Python workshop demos?' }).first().click();
    await click(page, 'Qualify');
    await fits(page);

    await page.getByRole('link', { name: 'Draft action' }).click();
    await page.getByLabel('What needs doing?').fill('Prepare a workshop demo');
    await expect(page.locator('select[name="product"]')).toBeDisabled();
    await click(page, 'Save draft');
    await page.waitForURL(/actions\?.*actionId=/);
    expect(page.url()).not.toContain('new=true');
    await page.reload();
    await page.getByLabel('What did you do?').fill('Demonstrated the exercise to a test audience.');
    await click(page, 'Mark as done');

    await click(page, 'Record a result');
    await page.getByLabel('How many').fill('5');
    await click(page, 'Save result');
    await expect(page.getByRole('strong').filter({ hasText: '5 replies' })).toBeVisible();
    await click(page, 'Correct 5 replies');
    await page.getByLabel('How many').fill('3');
    await page.getByLabel('Note (optional)').fill('Three asked for a second session.');
    await click(page, 'Save correction');
    await expect(page.getByText(/Before .*: 5 replies/)).toBeVisible();
    await fits(page);

    // The match says what was done about it, and the report counts what it says now.
    await page.goto(`/w/${slug}/explore?status=qualified`);
    await page.getByRole('button', { name: 'Looking for Python workshop demos?' }).click();
    await expect(page.getByText('Demonstrated the exercise to a test audience.')).toBeVisible();
    await expect(page.getByRole('strong').filter({ hasText: '3 replies' })).toBeVisible();
    await fits(page);
    await page.goto(`/w/${slug}/campaigns`);
    await expect(page.getByRole('heading', { name: 'Recorded by hand' })).toBeVisible();
    await expect(page.getByText('Verified activity')).toHaveCount(0);
    await fits(page);
    await page.goto(`/w/${slug}/explore?tab=signals`);
    await expect(page.getByRole('button', { name: 'Looking for Python workshop demos?' })).toHaveCount(1);
    done();
  });
}

test('a page shared from a phone opens the form for a signal', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 850 });
  const person = await signIn(page);
  await person.post('/products', { name: 'Open Lab', audience: 'Python developers', problem: 'Teaching with simulations', goal: 'First class', url: '' });
  await page.goto('/capture?title=Who+shows+a+demo%3F&text=We+meet+in+May.+https%3A%2F%2Fexample.org%2Fmeetup');
  await expect(page.getByLabel('Signal title')).toHaveValue('Who shows a demo?');
  await expect(page.getByLabel('Observation', { exact: true })).toHaveValue('We meet in May.');
  await expect(page.getByLabel('Original URL')).toHaveValue('https://example.org/meetup');
  await click(page, 'Add signal');
  await expect(page.getByRole('button', { name: 'Who shows a demo?' })).toBeVisible();
  expect((await page.request.get('/api/manifest.webmanifest')).ok()).toBe(true);
});
