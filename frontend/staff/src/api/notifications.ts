import { z } from 'zod';
import { request } from './client';

export const NOTIFICATION_TYPES = ['LeadWelcome', 'SalesNewLeadAlert', 'InstallationActivated'] as const;
export type NotificationType = (typeof NOTIFICATION_TYPES)[number];

/** An email the outbox couldn't send in its 24 hours of tries (GET /api/notifications/failed) */
export const failedNotificationSchema = z.object({
  id: z.guid(),
  type: z.enum(NOTIFICATION_TYPES),
  /** The person, or for the office's alert, the office; for a switch-on email, the customer */
  to: z.object({ name: z.string(), address: z.string() }),
  /** What it is about: a lead's emails name the lead; a switch-on email, its installation */
  lead: z.object({ id: z.number().int(), name: z.string() }).nullable(),
  installation: z.object({ id: z.number().int(), street: z.string() }).nullable(),
  createdAt: z.iso.datetime(),
  lastAttemptAt: z.iso.datetime().nullable(),
  /** Since it was saved, or since its last retry */
  attempts: z.number().int(),
  lastError: z.string().nullable(),
  retriedAt: z.iso.datetime().nullable(),
  /** Who retried it last; null when nobody did, or the account no longer exists */
  retriedBy: z.string().nullable(),
});
export type FailedNotification = z.infer<typeof failedNotificationSchema>;

export const failedPageSchema = z.object({
  items: z.array(failedNotificationSchema),
  page: z.number().int(),
  pageSize: z.number().int(),
  totalCount: z.number().int(),
});
export type FailedPage = z.infer<typeof failedPageSchema>;

export const FAILED_PAGE_SIZE = 20;

/**
 * An email the outbox is still trying after a failed attempt, or held back without a try of its own while the mail
 * server couldn't be reached (GET /api/notifications/retrying)
 */
export const retryingNotificationSchema = failedNotificationSchema.extend({
  nextAttemptAt: z.iso.datetime(),
  /** The gap between attempts now, by the outbox's schedule: longer after each failure; null while held back */
  retryEverySeconds: z.number().int().positive().nullable(),
  /** No try of its own yet: it waits behind one that found the mail server unreachable */
  heldBack: z.boolean(),
  /** When it stops trying and becomes Failed: 24 hours after it was saved, or retried */
  giveUpAt: z.iso.datetime(),
});
export type RetryingNotification = z.infer<typeof retryingNotificationSchema>;

export const retryingPageSchema = z.object({
  items: z.array(retryingNotificationSchema),
  page: z.number().int(),
  pageSize: z.number().int(),
  totalCount: z.number().int(),
});
export type RetryingPage = z.infer<typeof retryingPageSchema>;

export const RETRYING_KEY = ['notifications', 'retrying'] as const;

/** The 20 emails tried last that are still being tried; the count says how many in all. */
export const fetchRetrying = (signal?: AbortSignal) =>
  request(`/notifications/retrying?page=1&pageSize=${FAILED_PAGE_SIZE}`, { schema: retryingPageSchema, signal });

export const FAILED_KEY = ['notifications', 'failed'] as const;
export const failedPageKey = (page: number) => [...FAILED_KEY, page] as const;

/** One page of the failed emails, newest failure first. */
export const fetchFailed = (page: number, signal?: AbortSignal) =>
  request(`/notifications/failed?page=${page}&pageSize=${FAILED_PAGE_SIZE}`, { schema: failedPageSchema, signal });

/** Sends a failed email again, with another 24 hours; a 409 means it isn't failed any more. */
export const retryNotification = (id: string) => request(`/notifications/${id}/retry`, { method: 'POST' });

/** Sends every failed email again; the API answers how many. */
export const retryAllFailed = () =>
  request('/notifications/failed/retry', { method: 'POST', schema: z.object({ retried: z.number().int() }) });
