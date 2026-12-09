import type { Route } from '../../web/node_modules/@playwright/test';
export function fulfillDiagnostic(route: Route, options: { json?: unknown; status?: number }) {
  const data = options.json as { errorCode?: string } | undefined;
  const frame = options.status && options.status >= 400
    ? { type: 'error', errorCode: data?.errorCode?.includes('timeout') ? 'diagnostic_timeout' : data?.errorCode }
    : { type: 'result', result: data };
  return route.fulfill({ contentType: 'application/x-ndjson', body: JSON.stringify(frame) + '\n' });
}
