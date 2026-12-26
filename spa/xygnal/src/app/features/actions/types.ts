export const names: Record<string, string> = {
  manual: 'Other',
  caxadia: 'Caxadia',
  resend: 'Resend',
  x: 'X (Twitter)',
  instagram: 'Instagram',
  linkedin: 'LinkedIn',
  reddit: 'Reddit',
};

export const labels: Record<string, string> = {
  draft: 'Draft',
  review: 'In review',
  ready: 'Ready to act',
  completed: 'Completed',
  canceled: 'Canceled',
  queued: 'Queued',
  dispatching: 'Sending',
  uncertain: 'Check delivery',
  accepted: 'Accepted',
  published: 'Published',
  delivered: 'Delivered',
  failed: 'Failed',
  bounced: 'Delivery issue',
  checked: 'Checked',
};

const open = ['draft', 'review', 'ready', 'queued', 'dispatching', 'uncertain'];
export const isOpen = (action: Action) => open.includes(action.status);

export interface Grant {
  id: string;
  channel: string;
  productId: string;
  author: string;
  canPublish: boolean;
  /** The provider or the expiry ended it. Someone has to connect it again. */
  connectAgain: boolean;
  canRead: boolean;
  isTeam: boolean;
  webhook?: string;
  expiresAt: string;
}

export interface Connections {
  items: Grant[];
  channels: { channel: string; oauth: boolean; enabled: boolean; reason?: string }[];
}

export interface Draft {
  productId: string;
  title: string;
  ownerId?: string | null;
  channel: string;
  body?: string;
  cost: number;
  currency: string;
  destination?: string;
  opportunityId?: string | null;
  campaignId?: string | null;
  connectionId?: string | null;
  dueAt?: string | null;
  contactId?: string | null;
  replyToId?: string | null;
  audience?: string;
  altText?: string;
  subject?: string;
  imageBase64?: string;
  revision?: number;
}

export interface Action extends Draft {
  id: string;
  revision: number;
  status: string;
  author?: string;
  imageDigest?: string;
  problem?: string;
  receipt?: string;
  evidence?: string;
  /** How long it took. */
  minutes: number;
  updatedAt: string;
}

export interface Preview {
  action: Action;
  recipient?: string;
  finalBody: string;
  expiresAt: string;
  previewToken: string;
  accountId: string;
  endpoint: string;
}

/** A time for a `datetime-local` field, in the person's own time zone. */
export function dateInput(value: Date) {
  return new Date(value.getTime() - value.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
}
