import { NextResponse, type NextRequest } from 'next/server';

import { callApi } from '@/lib/api';
import { problem, refuseForeign } from '@/lib/guard';
import { seal, sessionCookie, sessionSeconds } from '@/lib/session';

const maxTokenLength = 512;

function options(request: NextRequest) {
  // A browser drops a Secure cookie that comes over http, so the local mode does without it. The Host has no other mode over http.
  const secure = (request.headers.get('x-forwarded-proto') ?? request.nextUrl.protocol).startsWith('https');
  return { httpOnly: true, sameSite: 'strict', secure, path: '/' } as const;
}

export async function POST(request: NextRequest) {
  const refused = refuseForeign(request);
  if (refused) {
    return refused;
  }

  const body: unknown = await request.json().catch(() => null);
  const token = typeof body === 'object' && body !== null && 'token' in body && typeof body.token === 'string' ? body.token.trim() : '';
  // Anything else cannot be a header.
  if (!/^[\x21-\x7e]+$/.test(token) || token.length > maxTokenLength) {
    return problem(401, 'The token is not accepted.');
  }

  try {
    const caller = await callApi('/api/v1/me', { token });
    if (!caller.ok) {
      return problem(caller.status === 401 ? 401 : 502, 'The token is not accepted.');
    }
  } catch {
    return problem(502, 'The API is not available.');
  }

  const response = new NextResponse(null, { status: 204 });
  response.cookies.set(sessionCookie, seal(token), { ...options(request), maxAge: sessionSeconds });
  return response;
}

export function DELETE(request: NextRequest) {
  const refused = refuseForeign(request);
  if (refused) {
    return refused;
  }

  const response = new NextResponse(null, { status: 204 });
  response.cookies.set(sessionCookie, '', { ...options(request), maxAge: 0 });
  return response;
}
