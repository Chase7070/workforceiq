import { hours } from '@/lib/api';

export type Day = { date: string; available: number; due: number; short: number; clash: boolean };
export type Overtime = { id: number; employeeId: number; employee: string; task: string | null; date: string; hours: number; reason: string; alternatives: string; status: string; approvedHours: number | null; from: string | null; to: string | null; decidedBy: string | null; decisionReason: string };
export type Concern = {
  id: number; employeeId: number; employee: string; taskId: number; task: string; dueAt: string; kind: string; details: string; proposedChange: string; hoursNeeded: number; hoursAvailable: number; raisedAt: string; status: string; outcome: string | null;
  response: string; reviewOn: string | null; answeredBy: string | null; waitingFor: string | null; earlier: { details: string; response: string; by: string } | null; canAppeal: boolean;
};

export const CONCERN: [string, string][] = [['TooMuchWork', 'There is more work than time'], ['TimeConflict', 'It clashes with something else'], ['WaitingOnOthers', 'I am waiting for someone else'], ['DisputedAllocation', 'It should not be my task']];
export const OUTCOME: Record<string, string> = { Rescheduled: 'The due day was moved', Reassigned: 'The task went to someone else', NoChange: 'No change' };

/** The first day by which the work no longer fits. */
export const problemDay = (plan: Day[]) => plan.find(d => d.short > 0);
export const planWords = (plan: Day[]) => `${hours(plan.reduce((sum, d) => sum + d.due, 0))} due and ${hours(plan.reduce((sum, d) => sum + d.available, 0))} free in the next two weeks`;
