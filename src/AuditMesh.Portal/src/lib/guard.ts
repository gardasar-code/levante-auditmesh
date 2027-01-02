export const maxBodyBytes = 256 * 1024;

/** A page of another origin can send a form with our cookie, but not JSON, and the browser says where a request comes from. */
export function refuseForeign(request: Request): Response | null {
  const site = request.headers.get('sec-fetch-site');
  const origin = request.headers.get('origin');
  const own = site === 'same-origin' || (site === null && origin !== null && URL.canParse(origin) && new URL(origin).host === request.headers.get('host'));
  if (!own) {
    return problem(403, 'The request comes from another site.');
  }

  if (request.headers.get('content-type')?.split(';')[0]?.trim() !== 'application/json') {
    return problem(415, 'Only JSON is accepted.');
  }

  return Number(request.headers.get('content-length') ?? 0) > maxBodyBytes ? problem(413, 'The request is too large.') : null;
}

export function problem(status: number, title: string): Response {
  return Response.json({ status, title }, { status, headers: { 'content-type': 'application/problem+json', 'cache-control': 'no-store' } });
}

/** The address of the page inside the server. A layout of Next.js does not know it. */
export const addressHeader = 'x-address';

/** Only a path of the portal itself. */
export function safeReturn(value: string | null | undefined): string {
  if (!value) {
    return '/';
  }

  const base = 'http://portal.invalid';
  const url = URL.canParse(value, base) ? new URL(value, base) : null;
  return url?.origin === base ? url.pathname + url.search : '/';
}
