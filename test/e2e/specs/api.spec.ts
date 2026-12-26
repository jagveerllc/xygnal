import { createHmac, randomUUID } from 'node:crypto';
import { expect, test, type APIRequestContext } from '@playwright/test';
import { APP } from '../lib/env.ts';
import { accounts, newPerson } from '../lib/session.ts';

// What only the whole stack shows: nginx in front of the API and MCP, and PostgreSQL behind them.

const product = { name: 'Signal Studio', audience: 'Game developers', problem: 'browser games', goal: 'First game published', url: 'https://example.org' };

async function mcp(request: APIRequestContext, token: string, name: string, args: object, refused = false): Promise<string> {
  const response = await request.post('/mcp', {
    headers: { Authorization: `Bearer ${token}`, Accept: 'application/json, text/event-stream' },
    data: { jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name, arguments: args } },
  });
  const text = await response.text();
  const data = text.startsWith('{') ? text : text.split('\n').find((line) => line.startsWith('data:'))!.slice(5);
  const { result } = JSON.parse(data);
  expect(result?.isError ?? false, text.slice(0, 300)).toBe(refused);
  return result.content[0].text;
}

test('only a signed-in person reaches a workspace, and only their own', async ({ request }) => {
  expect((await request.get('/api/workspaces')).status()).toBe(401);
  // Large tokens pass nginx and Kestrel: refused, not cut off.
  const large = await request.get('/api/workspaces', { headers: { Authorization: `Bearer ${'a'.repeat(15_000)}` } });
  expect(large.status()).toBe(401);
  const [ada, bea] = [await newPerson(request), await newPerson(request)];
  expect((await ada.get('/api/workspaces')).map((w: { kind: string }) => w.kind)).toEqual(['Personal']);
  await ada.call('GET', `/api/workspaces/${bea.slug}/products`, undefined, { expected: 404 });
});

test('an API key reads, writes once per key and never approves', async ({ request }) => {
  const ada = await newPerson(request);
  const { id: productId } = await ada.post('/products', product);
  const signal = { format: 'manual', productId, title: 'Game developers need help publishing browser games', url: 'https://example.org/community', text: 'How can we share browser games with beginners?' };
  expect(await ada.post('/imports', { ...signal, preview: false })).toMatchObject({ created: 1 });
  expect(await ada.post('/imports', { ...signal, preview: false })).toMatchObject({ duplicates: 1 });
  const [match] = (await ada.get('/opportunities')).items;

  const reader = await ada.post('/api-keys', { name: 'Reader' });
  const draft = { title: 'Publish a guide', body: 'Review the official submission rules.', productId, opportunityId: match.id };
  await ada.call('POST', '/actions', draft, { token: reader.secret, key: randomUUID(), expected: 403 });
  await ada.call('GET', '/contacts', undefined, { token: reader.secret, expected: 403 });
  expect(await mcp(request, reader.secret, 'list_products', {})).toContain('Signal Studio');
  await ada.call('DELETE', `/api-keys/${reader.key.id}`);
  await ada.call('GET', '/products', undefined, { token: reader.secret, expected: 401 });

  const { secret: token } = await ada.post('/api-keys', { name: 'Author', scopes: ['read', 'drafts', 'triage', 'outcomes'] });
  const key = randomUUID();
  const replies = await Promise.all(Array.from({ length: 6 }, () => ada.call('POST', '/actions', draft, { token, key })));
  expect(replies.filter((r) => r.replayed)).toHaveLength(5);
  const action = replies.find((r) => r.id);
  await ada.call('POST', `/actions/${action.id}/approve`, { revision: action.revision }, { token, key: randomUUID(), expected: 403 });
  await mcp(request, token, 'review_opportunity', { id: match.id, decision: 'qualify', revision: match.revision, reason: 'Creators asked for a demo.', idempotencyKey: randomUUID() });
  expect(await ada.get(`/opportunities/${match.id}`)).toMatchObject({ status: 'qualified' });
  const found = { productId, title: 'A meetup looks for games to show', url: 'https://example.org/meetup', deadline: '2099-05-01', idempotencyKey: randomUUID() };
  const added = await mcp(request, token, 'add_signal', found);
  expect(added).toContain('"created":1');
  const { items } = await ada.get(`/opportunities?productId=${productId}&q=meetup`);
  expect(added).toContain(`"opportunityId":"${items[0].id}"`);
  expect(await mcp(request, token, 'add_signal', found)).toContain('"replayed":true');
});

test('an assistant connected in Accounts gets what its owner allowed, until they disconnect it', async ({ request }) => {
  const ada = await newPerson(request);
  await ada.post('/products', product);
  const { workspaces } = await accounts(request, 'GET', `/people/${ada.slug}`);
  const connect = (scope: string) =>
    accounts(request, 'POST', '/connections', { who: ada.slug, workspaceId: workspaces[0].id, scope, resource: `${APP}/mcp` });
  const reader = await connect('xygnal.read');
  expect(await mcp(request, reader.token, 'list_products', {})).toContain('Signal Studio');
  const review = { id: randomUUID(), decision: 'qualify', revision: 1, reason: 'Asked for a demo.', idempotencyKey: randomUUID() };
  expect(await mcp(request, reader.token, 'review_opportunity', review, true)).toContain('does not have permission');
  await accounts(request, 'DELETE', `/connections/${reader.id}`);
  const gone = await request.post('/mcp', { headers: { Authorization: `Bearer ${reader.token}` }, data: {} });
  expect(gone.status()).toBe(401);
});

test('signed events count once and expired links count as unknown', async ({ request }) => {
  const ada = await newPerson(request);
  const { id: productId } = await ada.post('/products', product);
  const campaign = await ada.post('/campaigns', { productId, name: 'Jam', goal: 'Publish' });
  const link = await ada.post('/links', { campaignId: campaign.id });
  const reference = new URL(link.url).searchParams.get('xygnal');
  const key = await ada.post('/event-key', { productId });
  const now = new Date();
  const send = async (event: object, status = 200, delay = 0) => {
    const body = JSON.stringify(event);
    const stamp = String(Math.floor(Date.now() / 1000) + delay);
    const response = await request.post('/api/v1/events', {
      headers: {
        'Content-Type': 'application/json', 'X-Xygnal-Key': key.id, 'X-Xygnal-Timestamp': stamp,
        'X-Xygnal-Signature': createHmac('sha256', key.secret).update(`${stamp}.${body}`).digest('hex'),
      },
      data: Buffer.from(body),
    });
    expect(response.status(), await response.text()).toBe(status);
    return response.json();
  };
  const event = { eventId: randomUUID(), kind: 'activation', occurredAt: now.toISOString(), consent: true, reference, touchedAt: now.toISOString() };
  await send({ ...event, consent: false }, 400);
  await send(event, 401, -600);
  const replies = await Promise.all([send(event), send(event)]);
  expect(replies.map((r) => r.duplicate).sort()).toEqual([false, true]);
  await send({ ...event, eventId: randomUUID(), touchedAt: new Date(now.getTime() - 31 * 86_400_000).toISOString() });
  const { rows } = await ada.get('/analytics');
  expect(rows.reduce((sum: number, row: { unknownActivations: number }) => sum + row.unknownActivations, 0)).toBe(1);
  expect((await ada.get(`/analytics?campaignId=${campaign.id}`)).rows).toMatchObject([{ verifiedActivations: 1 }]);
});
