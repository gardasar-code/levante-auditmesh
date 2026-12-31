import { callApi } from '@/lib/api';
import { seal } from '@/lib/session';

export const dynamic = 'force-dynamic';

/** The portal is useful only while the API is ready and somebody can sign in: a missing or wrong key would refuse everybody. */
export async function GET() {
  try {
    seal('probe');
    const response = await callApi('/health/ready');
    return response.ok ? new Response('Healthy') : new Response('Unhealthy', { status: 503 });
  } catch {
    return new Response('Unhealthy', { status: 503 });
  }
}
