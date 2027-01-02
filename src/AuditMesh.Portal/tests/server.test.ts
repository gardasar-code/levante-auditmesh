// @vitest-environment node
import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

import { NextRequest, NextResponse } from 'next/server';
import { afterEach, beforeEach, expect, test, vi } from 'vitest';

import { DELETE, GET, POST, PUT } from '@/app/api/v1/[...path]/route';
import { DELETE as signOut, POST as signIn } from '@/app/api/session/route';
import { GET as ready } from '@/app/health/ready/route';
import { GET as live } from '@/app/health/live/route';
import { maxBodyBytes, refuseForeign, safeReturn } from '@/lib/guard';
import { buildContentSecurityPolicy } from '@/lib/security-headers';
import { open, seal, sessionCookie, sessionSeconds } from '@/lib/session';
import { proxy } from '@/proxy';

const own = { 'content-type': 'application/json', 'sec-fetch-site': 'same-origin' };
const api = vi.fn<(url: URL, init: RequestInit) => Promise<Response>>();

beforeEach(() => {
  vi.stubEnv('AUDITMESH_API_URL', 'http://api.test');
  api.mockReset();
  vi.stubGlobal('fetch', api);
});
afterEach(() => {
  globalThis.auditmeshSessionKey = undefined;
});

const request = (path: string, init: { method?: string; body?: string; headers?: Record<string, string>; token?: string } = {}) =>
  new NextRequest(`http://portal.test${path}`, {
    method: init.method,
    body: init.body,
    headers: { ...init.headers, ...(init.token ? { cookie: `${sessionCookie}=${seal(init.token)}` } : {}) },
  });

const session = (response: Response) => new NextResponse(null, { headers: response.headers }).cookies.get(sessionCookie);

test('a sealed token comes back only unchanged, in time and with the same key', () => {
  const sealed = seal('secret-token', 1_000);

  expect(sealed).not.toContain('secret-token');
  expect(open(sealed, 1_000 + sessionSeconds * 1000 - 1)).toBe('secret-token');
  expect(open(sealed, 1_000 + sessionSeconds * 1000)).toBeNull();
  const bytes = Buffer.from(sealed, 'base64url');
  bytes[bytes.length - 1]! ^= 1;
  expect(open(bytes.toString('base64url'), 1_000)).toBeNull();
  expect(open('short')).toBeNull();
  expect(open(undefined)).toBeNull();

  vi.stubEnv('PORTAL_SESSION_KEY', Buffer.alloc(32, 7).toString('base64'));
  expect(open(sealed, 1_000)).toBeNull();
  expect(open(seal('other'))).toBe('other');
  vi.stubEnv('PORTAL_SESSION_KEY', 'too-short');
  expect(() => seal('x')).toThrow('32 bytes');
});

test('the key can come from a file, and without a usable one the portal is not ready', async () => {
  const file = join(mkdtempSync(join(tmpdir(), 'auditmesh-')), 'session-key');
  api.mockImplementation(() => Promise.resolve(new Response('Healthy')));
  vi.stubEnv('PORTAL_SESSION_KEY', Buffer.alloc(32, 7).toString('base64'));
  const sealed = seal('token');

  vi.stubEnv('PORTAL_SESSION_KEY_FILE', file);
  expect((await ready()).status).toBe(503);
  writeFileSync(file, '');
  expect((await ready()).status).toBe(503);
  writeFileSync(file, `${Buffer.alloc(32, 7).toString('base64')}\n`);
  expect(open(sealed)).toBe('token');
  expect((await ready()).status).toBe(200);
});

test.each([
  [{ ...own }, undefined],
  [{ 'content-type': 'application/json; charset=utf-8', origin: 'http://portal.test', host: 'portal.test' }, undefined],
  [{ 'content-type': 'application/json' }, 403],
  [{ ...own, 'sec-fetch-site': 'cross-site' }, 403],
  [{ ...own, 'sec-fetch-site': 'same-site' }, 403],
  [{ 'content-type': 'application/json', origin: 'null', host: 'portal.test' }, 403],
  [{ 'content-type': 'application/json', origin: 'http://foreign.test', host: 'portal.test' }, 403],
  [{ 'sec-fetch-site': 'same-origin', 'content-type': 'text/plain' }, 415],
  [{ ...own, 'content-length': String(maxBodyBytes + 1) }, 413],
])('a change from %j is answered with %s', (headers, status) => {
  expect(refuseForeign(new Request('http://portal.test/', { method: 'POST', headers }))?.status).toBe(status);
});

test.each([
  ['/w/shop/runs?tab=usage', '/w/shop/runs?tab=usage'],
  [null, '/'],
  ['https://foreign.test/', '/'],
  ['//foreign.test/', '/'],
  ['/\\foreign.test/', '/'],
  ['javascript:alert(1)', '/'],
])('the way back %s leads to %s', (value, expected) => {
  expect(safeReturn(value)).toBe(expected);
});

test('signing in checks the token and stores it only sealed', async () => {
  api.mockResolvedValue(Response.json({}));

  const response = await signIn(request('/api/session', { method: 'POST', headers: { ...own, 'x-forwarded-proto': 'https' }, body: JSON.stringify({ token: ' good ' }) }));

  expect(response.status).toBe(204);
  expect(api.mock.calls[0]![1].headers).toEqual({ authorization: 'Bearer good' });
  const cookie = session(response)!;
  expect(cookie).toMatchObject({ httpOnly: true, sameSite: 'strict', secure: true, path: '/', maxAge: sessionSeconds });
  expect(open(cookie.value)).toBe('good');
});

test.each([
  [JSON.stringify({ token: 'bad' }), 401, 401],
  [JSON.stringify({ token: 'any' }), 500, 502],
  [JSON.stringify({ token: 'a b' }), null, 401],
  [JSON.stringify({ token: 5 }), null, 401],
  ['{', null, 401],
])('signing in with %s when the API says %s gives %s', async (body, answer, expected) => {
  if (answer) {
    api.mockResolvedValue(new Response(null, { status: answer }));
  }

  const response = await signIn(request('/api/session', { method: 'POST', headers: own, body }));

  expect(response.status).toBe(expected);
  expect(session(response)).toBeUndefined();
  expect(api).toHaveBeenCalledTimes(answer ? 1 : 0);
});

test('without the API signing in fails, signing out works', async () => {
  api.mockRejectedValue(new Error('refused'));

  expect((await signIn(request('/api/session', { method: 'POST', headers: own, body: '{"token":"x"}' }))).status).toBe(502);
  expect(signOut(request('/api/session', { method: 'DELETE', headers: own })).headers.get('set-cookie')).toMatch(/^auditmesh-session=;.*Max-Age=0/);
  expect(signOut(request('/api/session', { method: 'DELETE' })).status).toBe(403);
  expect((await signIn(request('/api/session', { method: 'POST' }))).status).toBe(403);
});

test('a request goes on with the token and only with known headers', async () => {
  api.mockResolvedValue(new Response('{"ok":true}', { status: 202, headers: { 'content-type': 'application/json', 'set-cookie': 'a=b', server: 'x' } }));

  const response = await POST(request('/api/v1/workspaces/shop/runs?x=1', { method: 'POST', token: 'mine', body: '{}', headers: { ...own, 'idempotency-key': 'k', 'x-forwarded-for': '1.2.3.4', authorization: 'Bearer foreign' } }));

  expect(response.status).toBe(202);
  expect(await response.json()).toEqual({ ok: true });
  expect(Object.fromEntries(response.headers)).toEqual({ 'cache-control': 'no-store', 'content-type': 'application/json' });
  const [url, init] = api.mock.calls[0]!;
  expect(String(url)).toBe('http://api.test/api/v1/workspaces/shop/runs?x=1');
  expect(init).toMatchObject({ method: 'POST', body: '{}', redirect: 'error', headers: { authorization: 'Bearer mine', 'idempotency-key': 'k', 'content-type': 'application/json' } });
  expect(init.headers).not.toHaveProperty('x-forwarded-for');
  expect(init.headers).not.toHaveProperty('cookie');
});

test.each([['PUT', PUT], ['DELETE', DELETE]] as const)('%s goes on, but not from another site', async (method, handler) => {
  api.mockResolvedValue(Response.json({}));
  expect((await handler(request('/api/v1/x?expectedVersion=1', { method, token: 'mine', headers: own }))).status).toBe(200);
  expect(api.mock.calls[0]![1].method).toBe(method);
  expect((await handler(request('/api/v1/x', { method, token: 'mine', headers: { ...own, 'sec-fetch-site': 'cross-site' } }))).status).toBe(403);
  expect(api).toHaveBeenCalledTimes(1);
});

test('a request without a session or from another site does not reach the API', async () => {
  expect((await GET(request('/api/v1/me'))).status).toBe(401);
  expect((await POST(request('/api/v1/x', { method: 'POST', token: 'mine', body: '{}', headers: { ...own, 'sec-fetch-site': 'cross-site' } }))).status).toBe(403);
  expect((await POST(request('/api/v1/x', { method: 'POST', token: 'mine', body: 'x'.repeat(maxBodyBytes + 1), headers: own }))).status).toBe(413);
  expect(api).not.toHaveBeenCalled();

  api.mockRejectedValue(new Error('refused'));
  expect((await GET(request('/api/v1/me', { token: 'mine' }))).status).toBe(502);
});

test('the policy allows only own scripts, and a new nonce for every page', () => {
  const first = proxy(request('/w/shop/runs')).headers.get('content-security-policy');
  const second = proxy(request('/w/shop/runs')).headers.get('content-security-policy');

  expect(first).not.toBe(second);
  expect(first).toContain("frame-ancestors 'none'");
  expect(first).not.toContain('unsafe-eval');
  expect(first).not.toMatch(/script-src[^;]*unsafe-inline/);
  expect(buildContentSecurityPolicy('n', true)).toContain('unsafe-eval');
});

test('the portal is ready only with the API', async () => {
  expect((await live()).status).toBe(200);
  api.mockResolvedValue(new Response(null, { status: 200 }));
  expect((await ready()).status).toBe(200);
  api.mockRejectedValue(new Error('refused'));
  expect((await ready()).status).toBe(503);
});

test('the address of a page is known inside the server, without the word of the browser', () => {
  const sent = request('/w/shop/findings/1?tab=a');
  sent.headers.set('x-address', 'https://foreign.invalid');
  expect(proxy(sent).headers.get('x-middleware-request-x-address')).toBe('/w/shop/findings/1?tab=a');
});
