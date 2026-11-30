import { ChartColumn, ClipboardCheck, House, Inbox, Mail, SolarPanel, Users, type LucideIcon } from 'lucide-react';
import type { Role } from '../api/auth';

export type Section = {
  path: string;
  /** In the navigation */
  label: string;
  /** The page's title */
  title: string;
  icon: LucideIcon;
};

/** The office's sections, in the navigation's order */
export const OFFICE: readonly Section[] = [
  { path: '/leads', label: 'Leads', title: 'Leads', icon: Inbox },
  { path: '/customers', label: 'Customers', title: 'Customers', icon: House },
  { path: '/installations', label: 'Installations', title: 'Installations', icon: SolarPanel },
  { path: '/production', label: 'Production', title: 'Production', icon: ChartColumn },
  { path: '/notifications', label: 'Notifications', title: 'Failed notifications', icon: Mail },
  { path: '/users', label: 'Users', title: 'Users', icon: Users },
];

/** A technician's whole app: the installations they are assigned to */
export const MY_WORK: Section = {
  path: '/my-work', label: 'My work', title: 'My work', icon: ClipboardCheck,
};

/** The sections an account sees in the navigation. The API checks the role on every request; this only hides links. */
export const sectionsFor = (role: Role): readonly Section[] => (role === 'Admin' ? OFFICE : [MY_WORK]);

/**
 * Whether an address belongs to a section this role sees: after a session ends on a shared computer, the next person
 * to sign in may be someone else, and the page the last one left isn't theirs to return to.
 */
export const opensFor = (role: Role, path: string) =>
  sectionsFor(role).some(s => path === s.path || path.startsWith(`${s.path}/`) || path.startsWith(`${s.path}?`));
