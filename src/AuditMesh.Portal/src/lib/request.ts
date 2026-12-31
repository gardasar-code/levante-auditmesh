import type { ProblemDetails } from './generated/model';

/** Status 0: there was no answer. */
export class ApiError extends Error {
  constructor(readonly status: number, message: string) {
    super(message);
    this.name = 'ApiError';
  }
}

const timeoutMs = 20_000;

/** Used by the generated client. Everything goes to the own origin; the session is in a cookie no script can read. */
export async function request<T>(url: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  if (init.method && init.method !== 'GET') {
    // The portal takes only JSON, also for a command without a body: a foreign form cannot send this header.
    headers.set('content-type', 'application/json');
  }

  let response: Response;
  try {
    const timeout = AbortSignal.timeout(timeoutMs);
    response = await fetch(url, { ...init, headers, signal: init.signal ? AbortSignal.any([init.signal, timeout]) : timeout });
  } catch (error) {
    if (init.signal?.aborted) {
      throw error;
    }

    throw new ApiError(0, '');
  }

  if (!response.ok) {
    const details = (await response.json().catch(() => null)) as ProblemDetails | null;
    throw new ApiError(response.status, details?.detail ?? details?.title ?? '');
  }

  return (await response.json()) as T;
}
