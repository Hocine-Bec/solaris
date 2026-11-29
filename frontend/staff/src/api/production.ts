import { z } from 'zod';
import { request } from './client';
import { addressSchema } from './leads';

/** How a system's day went (BR-P2), best first: judged against the fleet's pace that day (ADR 15) */
export const HEALTHS = ['Excellent', 'Good', 'Warning', 'Critical', 'Offline'] as const;
export type Health = (typeof HEALTHS)[number];

const day = z.iso.date();
const healthCountsSchema = z.array(z.object({ health: z.enum(HEALTHS), count: z.number().int() }));

/** The fleet's last day that has ended everywhere (GET /api/production/fleet, FR-P2) */
export const fleetDaySchema = z.object({
  day,
  /** The systems running that day, and how many of them sent readings */
  installations: z.number().int(),
  reporting: z.number().int(),
  /** The fleet's pace: what its middle system made of what it should; null below 10 reporting (ADR 15) */
  fleetMedianRatio: z.number().nullable(),
  actualKwh: z.number(),
  /** Every running system's, Offline ones too */
  expectedKwh: z.number(),
  counts: healthCountsSchema,
  /** Only the states with a system */
  states: z.array(z.object({ state: z.string(), counts: healthCountsSchema })),
  /** Up to 20 that weren't Excellent, worst first */
  worst: z.array(z.object({
    installationId: z.number().int(),
    address: addressSchema,
    customerName: z.string(),
    actualKwh: z.number(),
    expectedKwh: z.number(),
    /** Null when it sent nothing */
    ratio: z.number().nullable(),
    health: z.enum(HEALTHS),
  })),
});
export type FleetDay = z.infer<typeof fleetDaySchema>;
export type WorstPerformer = FleetDay['worst'][number];

/** The fleet's days in a range, oldest first (GET /api/production/fleet/days, FR-P5) */
export const fleetDaysSchema = z.object({
  days: z.array(z.object({
    day,
    installations: z.number().int(),
    reporting: z.number().int(),
    fleetMedianRatio: z.number().nullable(),
    /** Systems at any health but Excellent */
    needsALook: z.number().int(),
  })),
});
export type FleetTrendDay = z.infer<typeof fleetDaysSchema>['days'][number];

/** One local day of one system: only days that have ended, and only while it was switched on */
export const systemDaySchema = z.object({
  day,
  actualKwh: z.number(),
  expectedKwh: z.number(),
  /** False when it sent no readings at all that day (and its health is Offline) */
  reported: z.boolean(),
  health: z.enum(HEALTHS),
});
export type SystemDay = z.infer<typeof systemDaySchema>;

/** One system's month (GET /api/production/installations/{id}/years/{y}/months/{m}, FR-P3) */
export const monthSchema = z.object({
  installationId: z.number().int(),
  year: z.number().int(),
  month: z.number().int(),
  actualKwh: z.number(),
  expectedKwh: z.number(),
  days: z.array(systemDaySchema),
});
export type MonthProduction = z.infer<typeof monthSchema>;

/** One system's year (GET /api/production/installations/{id}/years/{y}, FR-P4): its 12 months and its days */
export const yearSchema = z.object({
  installationId: z.number().int(),
  year: z.number().int(),
  actualKwh: z.number(),
  expectedKwh: z.number(),
  months: z.array(z.object({ month: z.number().int(), actualKwh: z.number(), expectedKwh: z.number() })),
  days: z.array(systemDaySchema),
});
export type YearProduction = z.infer<typeof yearSchema>;

export const PRODUCTION_KEY = ['production'] as const;
export const fleetDayKey = [...PRODUCTION_KEY, 'fleet'] as const;
export const fleetDaysKey = (from: string, to: string) => [...PRODUCTION_KEY, 'fleet', 'days', from, to] as const;
export const monthKey = (id: number, year: number, month: number) => [...PRODUCTION_KEY, 'installation', id, year, month] as const;
export const yearKey = (id: number, year: number) => [...PRODUCTION_KEY, 'installation', id, year] as const;

export const fetchFleetDay = (signal?: AbortSignal) => request('/production/fleet', { schema: fleetDaySchema, signal });

/** Both days included (yyyy-MM-dd), at most 92 days apart */
export const fetchFleetDays = (from: string, to: string, signal?: AbortSignal) =>
  request(`/production/fleet/days?from=${from}&to=${to}`, { schema: fleetDaysSchema, signal });

export const fetchMonth = (id: number, year: number, month: number, signal?: AbortSignal) =>
  request(`/production/installations/${id}/years/${year}/months/${month}`, { schema: monthSchema, signal });

export const fetchYear = (id: number, year: number, signal?: AbortSignal) =>
  request(`/production/installations/${id}/years/${year}`, { schema: yearSchema, signal });
