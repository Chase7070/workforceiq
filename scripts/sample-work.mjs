// Adds meetings, a workload concern and an overtime request to the running demo. Run once, after sample-claims.mjs: node scripts/sample-work.mjs
import { as, daysAgo } from './api.mjs';

const ahead = n => { let d = n; while ([0, 6].includes(new Date(daysAgo(-d) + 'T12:00:00Z').getUTCDay()) || /-01-0[12]$/.test(daysAgo(-d))) d++; return daysAgo(-d); };
const plan = (who, kind, title, n, start, finish) => who.post('/commitments', { kind, title, date: ahead(n), start: start + ':00', finish: finish + ':00' });

const liam = await as('liam.walker');
await plan(liam, 'Meeting', 'Claims team meeting', 1, '09:00', '10:30');
await plan(liam, 'Training', 'Flood claims training', 2, '08:30', '17:00');
const { tasks } = await liam.get('/week');
if (tasks.length) {
  await liam.post(`/tasks/${tasks[0].id}/remaining`, { hours: 44 });
  await liam.post('/concerns', { taskId: tasks[0].id, kind: 'TooMuchWork', details: 'The training takes a full day this week.', proposedChange: 'Move the due day to the week after.' });
}
const owen = await as('owen.scott');
await owen.post('/overtime', { date: ahead(1), hours: 2, reason: 'Month end payment checks.', alternatives: 'Ruby Evans is on leave that day.', taskId: null });
console.log('Added two appointments, one workload concern and one overtime request.');
