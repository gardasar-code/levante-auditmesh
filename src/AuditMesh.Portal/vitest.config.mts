import { fileURLToPath } from 'node:url';

import { defineConfig } from 'vitest/config';

export default defineConfig({
  resolve: { alias: { '@': fileURLToPath(new URL('src', import.meta.url)), 'server-only': fileURLToPath(new URL('tests/empty.ts', import.meta.url)) } },
  oxc: { jsx: { runtime: 'automatic' } },
  test: {
    include: ['tests/**/*.test.{ts,tsx}'],
    setupFiles: ['tests/setup.ts'],
    restoreMocks: true,
    unstubGlobals: true,
    unstubEnvs: true,
    coverage: {
      include: ['src/**/*.{ts,tsx}'],
      // Generated code, and what only a running server shows: the browser tests (e2e/) check it.
      exclude: ['src/lib/generated/**', 'src/app/**/{page,layout,providers}.tsx', 'src/instrumentation.ts', 'src/lib/caller.ts', 'src/i18n/server.ts', 'src/theme/**'],
      reporter: ['text-summary', 'text'],
      thresholds: { lines: 80, branches: 80, functions: 80, statements: 80 },
    },
  },
});
