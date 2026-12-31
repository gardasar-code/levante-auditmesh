import type { NextRequest } from 'next/server';

import { callApi } from '@/lib/api';
import { maxBodyBytes, problem, refuseForeign } from '@/lib/guard';
import { open, sessionCookie } from '@/lib/session';

const requestHeaders = ['accept', 'content-type', 'idempotency-key'];
const responseHeaders = ['content-type', 'content-disposition', 'etag'];

/** Passes a request on with the token of the session. Rights are checked by the API. */
async function forward(request: NextRequest, body?: string): Promise<Response> {
  const token = open(request.cookies.get(sessionCookie)?.value);
  if (!token) {
    return problem(401, 'Sign in first.');
  }

  const headers = Object.fromEntries(requestHeaders.flatMap((name) => {
    const value = request.headers.get(name);
    return value ? [[name, value]] : [];
  }));
  let answer: Response;
  try {
    answer = await callApi(request.nextUrl.pathname + request.nextUrl.search, { token, method: request.method, body, headers });
  } catch {
    return problem(502, 'The API is not available.');
  }

  const passed = new Headers({ 'cache-control': 'no-store' });
  for (const name of responseHeaders) {
    const value = answer.headers.get(name);
    if (value) {
      passed.set(name, value);
    }
  }

  return new Response(answer.body, { status: answer.status, headers: passed });
}

export function GET(request: NextRequest) {
  return forward(request);
}

async function change(request: NextRequest) {
  const refused = refuseForeign(request);
  if (refused) {
    return refused;
  }

  const body = await request.text();
  return Buffer.byteLength(body) > maxBodyBytes ? problem(413, 'The request is too large.') : forward(request, body);
}

export { change as POST, change as PUT, change as DELETE };
