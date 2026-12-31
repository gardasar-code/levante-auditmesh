import { callApi } from '@/lib/api';

export const dynamic = 'force-dynamic';

async function readVersion(): Promise<string | null> {
  try {
    const response = await callApi('/api/v1/system');
    if (!response.ok) {
      return null;
    }

    const body: unknown = await response.json();
    return typeof body === 'object' && body !== null && 'version' in body && typeof body.version === 'string'
      ? body.version
      : null;
  } catch {
    return null;
  }
}

/** A shell that proves the connection. The real screens come with #19. */
export default async function HomePage() {
  const version = await readVersion();

  return (
    <main>
      <h1>Levante.AuditMesh</h1>
      {version === null ? <p role="alert">The API is not available.</p> : <p>API version: {version}</p>}
    </main>
  );
}
