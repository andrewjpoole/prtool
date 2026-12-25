import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// Dev: set PRTOOL_ORIGIN=http://127.0.0.1:<port> to proxy /api to a running `prtool serve`.
// Open the dev server at http://127.0.0.1:5173 (cookies are not port-scoped, so the login cookie is sent).
const target = process.env.PRTOOL_ORIGIN;

export default defineConfig({
  base: '/',
  plugins: [react()],
  build: {
    outDir: 'dist',
    assetsDir: 'assets',
    sourcemap: false,
    modulePreload: { polyfill: false },
    assetsInlineLimit: 0,
  },
  server: {
    host: '127.0.0.1',
    proxy: target
      ? {
          '/api': {
            target,
            changeOrigin: true,
            configure: (proxy) => {
              proxy.on('proxyReq', (req) => req.setHeader('origin', target));
            },
          },
        }
      : undefined,
  },
  test: {
    environment: 'node',
    include: ['src/**/*.test.ts'],
  },
});
