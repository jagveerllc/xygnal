import { expect, test } from '@playwright/test';
import { click, fits, watch } from '../lib/page.ts';
import { accounts, newPerson, signIn, Workspace } from '../lib/session.ts';

for (const width of [1440, 390]) {
  test(`a Team shares its work: an owner, the people of a match and a calendar at ${width} px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 860 });
    const [ada, ben] = [await accounts(page.request, 'POST', '/people', {}), await newPerson(page.request)];
    const slug = `${ada.username}-crew`;
    await accounts(page.request, 'POST', '/teams', { name: 'Crew', slug, owner: ada.username, members: { [ben.slug]: 'admin' } });
    // Someone can get work once they have opened the app.
    const { access_token } = await accounts(page.request, 'POST', `/people/${ben.slug}/tokens`);
    await new Workspace(page.request, access_token, slug).get('/products');
    const crew = new Workspace(page.request, (await signIn(page, ada.username)).token, slug);
    const { id: productId } = await crew.post('/products', {
      name: 'Sandbox', audience: 'Python developers', problem: 'Testing small games', goal: 'Publish a first game', url: 'https://example.org',
    });
    const deadline = new Date(Date.now() + 40 * 86_400_000).toISOString().slice(0, 10);
    await crew.post('/imports', {
      productId, format: 'manual', preview: false, title: 'Call for talks about small games', text: 'Python developers testing small games',
      url: 'https://example.org/talks', deadline,
    });
    const done = watch(page);

    await page.goto(`/w/${slug}/explore?status=`);
    await page.getByRole('link', { name: /Call for talks/ }).or(page.getByRole('button', { name: /Call for talks/ })).first().click();
    await click(page, 'Qualify');
    await click(page, 'More');
    await page.getByRole('menuitem', { name: 'Assign' }).click();
    const members: { name: string; me: boolean }[] = await crew.get('/members');
    await page.getByLabel('Owner').selectOption(members.find((m) => !m.me)!.name);
    await click(page, 'Save decision');
    await expect(page.getByText(/^· Assigned to /)).toBeVisible();
    const emails = await accounts(page.request, 'GET', `/emails?to=${ben.slug}`);
    expect(JSON.stringify(emails)).toContain('assigned you the match “Call for talks about small games”');
    await fits(page);

    await page.getByRole('link', { name: 'Add a contact' }).click();
    await expect(page.getByPlaceholder('e.g. Workshop registration form')).toHaveValue('Call for talks about small games');
    await page.getByLabel('Name', { exact: true }).fill('Grace');
    await page.getByLabel('Email', { exact: true }).fill('grace@example.org');
    await click(page, 'Save contact');
    await expect(page.getByText('Met at', { exact: true })).toBeVisible();
    await fits(page);
    await click(page, '← All contacts');
    await click(page, 'Import a file');
    await page.locator('input[type=file]').setInputFiles({
      name: 'people.csv', mimeType: 'text/csv',
      buffer: Buffer.from('name,email,source,permission\nLinus,linus@example.org,Workshop,"Ticked the box, 3 May"\nGrace,GRACE@example.org,Workshop,\n'),
    });
    await click(page, 'Preview import');
    await expect(page.getByText('1 new · 1 duplicate')).toBeVisible();
    await fits(page);
    await click(page, 'Confirm import');
    await expect(page.getByRole('button', { name: /Linus/ })).toBeVisible();
    await page.getByLabel('Search contacts').fill('call for');
    await click(page, 'Search');
    await expect(page.getByRole('button', { name: /Linus/ })).toBeHidden();
    await expect(page.getByRole('button', { name: /Grace/ })).toBeVisible();

    await page.goto(`/w/${slug}/explore?status=qualified`);
    await page.getByRole('link', { name: /Call for talks/ }).or(page.getByRole('button', { name: /Call for talks/ })).first().click();
    await expect(page.getByRole('link', { name: /Grace/ })).toBeVisible();

    await page.goto(`/w/${slug}/actions`);
    await click(page, 'Calendar');
    await click(page, 'Make an address');
    const address = await page.getByTestId('calendar-url-value').inputValue();
    await fits(page);
    const calendar = async () => (await page.request.get(new URL(address).pathname)).text();
    // It is Ben's now.
    expect(await calendar()).not.toContain('Call for talks');
    await crew.post('/actions', { productId, title: 'Write the talk', dueAt: `${deadline}T09:00:00Z` });
    expect(await calendar()).toContain('SUMMARY:Write the talk');

    // A name that no server can have: nothing leaves this computer.
    await page.goto(`/w/${slug}/settings/channel`);
    await page.getByTestId('channel-address').fill('https://hooks.invalid/services/studio');
    await expect(page.getByTestId('channel-event-action.review')).toBeChecked();
    await page.getByTestId('channel-event-match.deadline').uncheck();
    await page.getByTestId('channel-save').click();
    await expect(page.getByText(/Posting to hooks\.invalid/)).toBeVisible();
    expect((await crew.get('/channel')).events).toEqual(['match.found', 'action.review', 'source.stopped']);
    await fits(page);
    done();
  });
}
