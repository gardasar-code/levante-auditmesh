import { NextResponse, type NextRequest } from 'next/server';

import { addressHeader } from '@/lib/guard';
import { buildContentSecurityPolicy, createNonce } from '@/lib/security-headers';

/** The content security policy, and the address for the way back after the sign-in. Rights are checked by the API on every request. */
export function proxy(request: NextRequest) {
  const nonce = createNonce();
  const policy = buildContentSecurityPolicy(nonce, process.env.NODE_ENV === 'development');
  const headers = new Headers(request.headers);
  headers.set('x-nonce', nonce);
  headers.set('content-security-policy', policy);
  headers.set(addressHeader, request.nextUrl.pathname + request.nextUrl.search);
  const response = NextResponse.next({ request: { headers } });
  response.headers.set('content-security-policy', policy);
  return response;
}

export const config = { matcher: ['/((?!_next/static|_next/image|health|api).*)'] };
