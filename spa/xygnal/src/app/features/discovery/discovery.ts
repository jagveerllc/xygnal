import { FileResult } from '@/shared/file-import';

export interface Source {
  id: string;
  productId: string;
  kind: string;
  name: string;
  url?: string;
  status: 'ready' | 'pending' | 'partial' | 'failed' | 'paused' | 'expired';
  lastSuccessAt?: string;
  nextRunAt?: string;
  message?: string;
  itemCount: number;
  revision: number;
  allowExport: boolean;
  /** Set for everything but the directory, which stays until it is removed. */
  expiresAt?: string;
  intervalHours: number;
  secret?: string;
}
export interface Evidence {
  id: string;
  sourceId: string;
  productId: string;
  opportunityId: string;
  title: string;
  text: string;
  url?: string;
  deadline?: string;
  sourceName: string;
  observedAt: string;
  publishedAt?: string;
  revision: number;
  origin?: string;
}
export interface Opportunity {
  id: string;
  productId: string;
  /** What the directory says it is. Nothing: a post. */
  kind?: string;
  title: string;
  text: string;
  url?: string;
  deadline?: string;
  score: number;
  recommendation: 'act' | 'investigate' | 'archive';
  reason: string;
  nextStep: string;
  status: string;
  ownerId?: string;
  snoozeUntil?: string;
  signalCount: number;
  conflict: boolean;
  updatedAt: string;
  revision: number;
  timeZone?: string;
  /** The AI model judged the fit and wrote the reason. */
  byAi: boolean;
  /** An action is open, they are all finished, or the deadline passed before that. */
  progress?: 'planned' | 'done' | 'missed';
}
export interface Detail extends Opportunity {
  signals: Evidence[];
  history: { at: string; by: string; decision: string; reason?: string }[];
}
export interface View {
  id: string;
  name: string;
  productId?: string;
  tab: 'opportunities' | 'signals';
  q?: string;
  status?: string;
  kind?: string;
  shared: boolean;
  canDelete: boolean;
}
export type ImportResult = FileResult<{
  title: string;
  url?: string;
  text?: string;
  deadline?: string;
  withdrawn?: boolean;
}>;
export interface Task {
  id: string;
  productId: string;
  title: string;
  status: string;
  dueAt?: string;
  channel: string;
  ownerId?: string;
}

/** Where it stands, in one word. */
export function stage(item: Opportunity): string {
  if (['closed', 'dismissed'].includes(item.status)) return item.status;
  return item.progress ?? (item.status === 'new' ? item.recommendation : item.status);
}

export const statuses = [
  { id: 'active', label: 'Active' },
  { id: 'new', label: 'New' },
  { id: 'qualified', label: 'Qualified' },
  { id: 'waiting', label: 'Qualified, no action yet' },
  { id: 'due', label: 'Due in 14 days' },
  { id: 'snoozed', label: 'Snoozed' },
  { id: 'dismissed', label: 'Dismissed' },
  { id: 'closed', label: 'Closed' },
  { id: '', label: 'All decisions' },
];

export const kinds = [
  { id: '', label: 'Everything', one: '' },
  { id: 'post', label: 'Posts', one: 'Post' },
  { id: 'event', label: 'Events', one: 'Event' },
  { id: 'group', label: 'Communities', one: 'Community' },
  { id: 'newsletter', label: 'Newsletters', one: 'Newsletter' },
  { id: 'podcast', label: 'Podcasts', one: 'Podcast' },
  { id: 'launch', label: 'Places to launch', one: 'Place to launch' },
  { id: 'funding', label: 'Funding and awards', one: 'Funding or award' },
];

/** What it is, for a place from the directory. */
export function kindOf(item: Opportunity): string | undefined {
  return item.kind && kinds.find((k) => k.id === item.kind)?.one;
}

/** What a list says about it: the model's reason tells more than the start of the post. */
export function summary(item: Opportunity): string {
  return item.byAi || item.recommendation === 'archive'
    ? item.reason
    : item.text?.trim() || item.nextStep;
}
