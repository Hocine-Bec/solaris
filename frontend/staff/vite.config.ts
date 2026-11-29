import { fileURLToPath } from 'node:url';
import react from '@vitejs/plugin-react-swc';
import { loadEnv, searchForWorkspaceRoot, type Plugin, type ProxyOptions } from 'vite';
import { defineConfig } from 'vitest/config';

const brand = fileURLToPath(new URL('../brand', import.meta.url));

// The deployed site sends / and /crm to /crm/ (deploy/Caddyfile); the development and preview servers do the same, rather
// than showing Vite's "did you mean /crm/" page.
const BASE = '/crm/';
const toBase: Plugin = {
  name: 'redirect-to-base',
  configureServer: server => void server.middlewares.use(redirectToBase),
  configurePreviewServer: server => void server.middlewares.use(redirectToBase),
};
function redirectToBase(request: { url?: string }, response: { writeHead(status: number, headers: Record<string, string>): { end(): void } }, next: () => void) {
  const [path, query] = (request.url ?? '').split(/\?(.*)/s, 2);
  if (path === '/' || path === BASE.slice(0, -1)) response.writeHead(302, { Location: BASE + (query ? `?${query}` : '') }).end();
  else next();
}

export default defineConfig(({ mode }) => {
  // Where the API runs, for the development and preview servers. Not built into the app (no VITE_ prefix).
  const { API_PROXY_TARGET = 'http://localhost:5228' } = loadEnv(mode, process.cwd(), '');
  // The app calls /api on its own address, so the API's session cookie stays on one site; these servers pass it on.
  // When the API isn't running, they answer as a gateway does (502) rather than with Vite's 500, so the app says the
  // server didn't answer instead of reporting an error in it.
  const proxy: Record<string, ProxyOptions> = {
    '/api': {
      target: API_PROXY_TARGET,
      configure: server => server.on('error', (_error, _request, response) => {
        if ('writeHead' in response && !response.headersSent)
          response.writeHead(502, { 'Content-Type': 'text/plain' }).end(`The API isn't answering at ${API_PROXY_TARGET}.`);
      }),
    },
  };

  return {
    // The deployed site serves this app under /crm/, next to the API's /api on the same origin (ADR 7); the
    // development and preview servers use the same path, so the app is checked as it is deployed.
    base: BASE,
    plugins: [react(), toBase],
    server: {
      port: 5174,   // the marketing site's server takes 5173
      proxy,
      // The tokens, fonts and components live in ../brand, shared with the marketing site.
      fs: { allow: [searchForWorkspaceRoot(process.cwd()), brand] },
    },
    preview: { port: 5174, proxy },
    test: {
      include: ['src/**/*.test.ts'],
      environment: 'node',
    },
  };
});
