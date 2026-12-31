// Runs the standalone build. Next.js leaves it to the installation to put the static files next to the server.
import { cpSync } from 'node:fs';

cpSync('.next/static', '.next/standalone/.next/static', { recursive: true });
await import('./.next/standalone/server.js');
