// Signs in and calls the running demo, for the sample scripts.
import { readFileSync } from 'node:fs';

const settings = JSON.parse(readFileSync(new URL('../backend/src/WorkforceIQ.Api/appsettings.Development.json', import.meta.url)));
const base = 'http://localhost:5100/api/v1';
const sessions = {};

async function send(who, method, path, body) {
  const response = await fetch(base + path, { method, body: body && JSON.stringify(body), headers: { 'Content-Type': 'application/json', 'X-WorkforceIQ': '1', Cookie: sessions[who] ?? '' } });
  if (!response.ok) throw new Error(`${who} ${path}: ${await response.text()}`);
  if (path === '/auth/login') sessions[who] = response.headers.getSetCookie().map(c => c.split(';')[0]).join('; ');
  const text = await response.text();
  return text ? JSON.parse(text) : null;
}
export const user = name => name.toLowerCase().replace(' ', '.');
export async function as(who) {
  if (!sessions[who]) await send(who, 'POST', '/auth/login', { email: who + '@workforceiq.example', password: settings.Demo.Password });
  return { get: path => send(who, 'GET', path), post: (path, body = {}) => send(who, 'POST', path, body) };
}
export const daysAgo = n => new Date(Date.now() - n * 864e5).toLocaleDateString('en-CA', { timeZone: 'Pacific/Auckland' });
