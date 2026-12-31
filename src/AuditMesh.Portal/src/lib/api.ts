import 'server-only';

const timeoutMs = 5_000;

/** Calls the REST API from the portal server. The browser never learns the address. */
export async function callApi(path: string): Promise<Response> {
  const base = process.env.AUDITMESH_API_URL;
  if (!base) {
    throw new Error('AUDITMESH_API_URL is not set.');
  }

  return fetch(new URL(path, base), { cache: 'no-store', redirect: 'error', signal: AbortSignal.timeout(timeoutMs) });
}
