import type { NextConfig } from 'next';

// The browser only ever talks to this address. Everything under /api goes on to the .NET service.
const api = process.env.API_URL ?? 'http://localhost:5100';

const config: NextConfig = {
  // The browser tests build into their own folder, so they can run while the demo is open.
  distDir: process.env.NEXT_DIST_DIR ?? '.next',
  devIndicators: false,
  poweredByHeader: false,
  // The local model can need more than the usual 30 seconds for an answer.
  experimental: { proxyTimeout: 190_000 },
  rewrites: async () => [{ source: '/api/:path*', destination: `${api}/api/:path*` }],
  headers: async () => [{ source: '/:path*', headers: [{ key: 'X-Frame-Options', value: 'DENY' }, { key: 'Referrer-Policy', value: 'same-origin' }] }],
};

export default config;
