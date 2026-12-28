import { defineConfig, devices } from '@playwright/test';

// PW_WS: use the browser started by browser-server.mjs instead of launching one.
const ws = process.env.PW_WS;

// The tests run their own copy of the app on ports 3101 and 5101 with the workforceiq_test database, so the demo data is never touched.
export default defineConfig({
  testDir: './tests',
  workers: 1,
  timeout: 60_000,
  reporter: [['line']],
  use: { baseURL: 'http://localhost:3101', screenshot: 'only-on-failure', actionTimeout: 8_000, timezoneId: 'Pacific/Auckland', ...(ws ? { connectOptions: { wsEndpoint: ws } } : { channel: 'chrome' }) },
  projects: [
    { name: 'desktop', use: { viewport: { width: 1280, height: 900 } } },
    { name: 'phone', testMatch: /phone/, use: { ...devices['Pixel 7'], ...(ws ? {} : { channel: 'chrome' }) } },
  ],
  webServer: [
    {
      command: 'dotnet run --no-launch-profile --project ../backend/src/WorkforceIQ.Api', url: 'http://localhost:5101/api/v1/health', reuseExistingServer: true, timeout: 120_000,
      env: { ASPNETCORE_ENVIRONMENT: 'Development', ASPNETCORE_URLS: 'http://localhost:5101', ConnectionStrings__Core: 'Host=127.0.0.1;Database=workforceiq_test', Demo__Password: 'test-only-password', Demo__History: 'false', Assistant__Url: 'http://127.0.0.1:18765/' },
    },
    { command: 'npx next build && npx next start -H localhost -p 3101', cwd: '../web', url: 'http://localhost:3101/login', reuseExistingServer: true, timeout: 180_000, env: { API_URL: 'http://localhost:5101', NEXT_DIST_DIR: '.next-e2e' } },
  ],
});
