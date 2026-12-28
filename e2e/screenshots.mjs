// Takes pictures of the main pages of the running demo. node screenshots.mjs <folder> <list.json>
// The list holds [file name, person, path, optional button to open], and each page is taken at desktop and phone width.
import { chromium } from '@playwright/test';
import { mkdirSync, readFileSync } from 'node:fs';

const [, , folder, list] = process.argv;
const { Demo } = JSON.parse(readFileSync(new URL('../backend/src/WorkforceIQ.Api/appsettings.Development.json', import.meta.url)));
mkdirSync(folder, { recursive: true });
const browser = await chromium.launch({ channel: 'chrome' });
const pages = {};
for (const [name, who, path, open] of JSON.parse(readFileSync(list, 'utf8'))) {
  if (!pages[who]) {
    const context = await browser.newContext({ baseURL: process.env.BASE ?? 'http://localhost:3100', viewport: { width: 1280, height: 860 }, deviceScaleFactor: 2, timezoneId: 'Pacific/Auckland' });
    pages[who] = await context.newPage();
    await pages[who].goto('/login');
    if (who) {
      await pages[who].getByLabel('Work email').fill(who + '@workforceiq.example');
      await pages[who].getByLabel('Password').fill(Demo.Password);
      await pages[who].getByRole('button', { name: 'Sign in' }).click();
      await pages[who].getByRole('button', { name: 'Sign out' }).waitFor();
    }
  }
  const page = pages[who];
  for (const [size, width] of [['desktop', 1280], ['phone', 390]]) {
    await page.setViewportSize({ width, height: 860 });
    await page.goto(path);
    await page.waitForLoadState('networkidle');
    if (open) await page.getByRole('button', { name: open, exact: true }).first().click();
    const wide = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth);
    if (wide > 0) console.log(`${name} ${size}: ${wide}px too wide`);
    await page.screenshot({ path: `${folder}/${name}-${size}.png`, fullPage: true });
  }
}
await browser.close();
