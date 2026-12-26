import { formatNumber } from '@jagveerllc/platform/i18n';

export interface Campaign {
  id: string;
  productId: string;
  name: string;
  goal: string;
  revision: number;
  /** The day of the launch that it plans. */
  launchOn?: string | null;
}

/** What this page needs of an action. */
export interface CampaignAction {
  id: string;
  productId: string;
  title: string;
  campaignId?: string | null;
  contactId?: string | null;
  channel: string;
  status: string;
}

/** A result that somebody reported. It stopped counting at `replacedAt`, for `replacedBy` or because it was removed. */
export interface Outcome {
  id: string;
  actionId: string;
  action: string;
  kind: string;
  count: number;
  occurredAt: string;
  note?: string;
  minutes: number;
  spendCents: number;
  revenueCents: number;
  replacedAt?: string;
  replacedBy?: string;
}

/** The kinds of results, each with its name for one and for more. */
export const outcomeKinds: Record<string, [string, string]> = {
  reply: ['reply', 'replies'],
  submitted: ['submission', 'submissions'],
  accepted: ['acceptance', 'acceptances'],
  declined: ['rejection', 'rejections'],
  visit: ['visit', 'visits'],
  signup: ['signup', 'signups'],
  activation: ['activation', 'activations'],
  sale: ['sale', 'sales'],
  refund: ['refund', 'refunds'],
  other: ['other result', 'other results'],
};

export const outcomeText = ({ kind, count }: { kind: string; count: number }) =>
  `${formatNumber(count)} ${outcomeKinds[kind]?.[count === 1 ? 0 : 1] ?? kind}`;

/** "45 min" or "2 h 15 min". Nothing for no time. */
export function timeText(minutes: number) {
  const hours = Math.floor(minutes / 60);
  return [hours && `${formatNumber(hours)} h`, minutes % 60 && `${minutes % 60} min`]
    .filter(Boolean)
    .join(' ');
}

/** What it took and brought in, without the parts that are zero. */
export function effortText(minutes: number, spendCents: number, salesCents: number) {
  const dollars = (cents: number) =>
    formatNumber(cents / 100, { style: 'currency', currency: 'USD' });
  return [
    salesCents && `${dollars(salesCents)} net sales`,
    timeText(minutes),
    spendCents && `${dollars(spendCents)} spent`,
  ]
    .filter(Boolean)
    .join(' · ');
}
