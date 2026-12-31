import 'server-only';

const timeoutMs = 15_000;

interface CallOptions {
  token?: string;
  method?: string;
  body?: string;
  headers?: Record<string, string>;
}

/** Calls the REST API from the portal server. The browser never learns the address. */
export async function callApi(path: string, { token, method = 'GET', body, headers }: CallOptions = {}): Promise<Response> {
  const base = process.env.AUDITMESH_API_URL;
  if (!base) {
    throw new Error('AUDITMESH_API_URL is not set.');
  }

  return fetch(new URL(path, base), {
    method,
    body,
    headers: { ...headers, ...(token ? { authorization: `Bearer ${token}` } : {}) },
    cache: 'no-store',
    redirect: 'error',
    signal: AbortSignal.timeout(timeoutMs),
  });
}
