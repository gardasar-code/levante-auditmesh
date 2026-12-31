import { defineConfig } from 'orval';

/** The contract is the committed document of the API. The result is committed too, so a change is visible in a review. */
export default defineConfig({
  auditmesh: {
    input: '../../docs/api/openapi.v1.json',
    output: {
      target: 'src/lib/generated/api.ts',
      schemas: 'src/lib/generated/model',
      client: 'react-query',
      httpClient: 'fetch',
      mode: 'split',
      clean: true,
      override: {
        mutator: { path: 'src/lib/request.ts', name: 'request' },
        fetch: { includeHttpResponseReturnType: false },
      },
    },
  },
});
