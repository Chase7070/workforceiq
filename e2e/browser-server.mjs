// One throwaway headless Chrome for test runs that cannot start their own (the Codex sandbox).
// It uses an empty temporary profile, never the user's own Chrome data, and listens on this Mac only.
import { chromium } from '@playwright/test';

const server = await chromium.launchServer({ channel: 'chrome', headless: true, host: '127.0.0.1', port: 9333, wsPath: '/workforceiq' });
console.log(server.wsEndpoint());
