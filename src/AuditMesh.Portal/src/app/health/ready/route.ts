import { callApi } from '@/lib/api';

export const dynamic = 'force-dynamic';

/** The portal is useful only while the API is ready. */
export async function GET() {
  try {
    const response = await callApi('/health/ready');
    return response.ok ? new Response('Healthy') : new Response('Unhealthy', { status: 503 });
  } catch {
    return new Response('Unhealthy', { status: 503 });
  }
}
