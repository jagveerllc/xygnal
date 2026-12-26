import { Component, computed, inject } from '@angular/core';
import { ChannelCard, ChannelEvent } from '@jagveerllc/platform/channels';
import { Portfolio } from '@/portfolio';

/** `/w/:slug/settings/channel`: where the workspace's news is posted, for its Owners and Admins. */
@Component({
  selector: 'app-channel-page',
  imports: [ChannelCard],
  template: `<div class="page">
    <div class="page-header">
      <div>
        <h1 class="page-title">Channel</h1>
        <p class="page-subtitle">The workspace’s news, posted where you talk.</p>
      </div>
    </div>
    <app-channel-card heading="Post to a channel" [path]="p.base() + '/channel'" [events]="news()">
      Tell a channel in Slack or Teams, or a server of your own, what happens in
      {{ p.workspace.current()?.name }}. Contacts are never named, and matches from sources for
      internal use are posted without their titles.
    </app-channel-card>
  </div>`,
})
export class ChannelPage {
  readonly p = inject(Portfolio);
  readonly news = computed<ChannelEvent[]>(() => [
    {
      id: 'match.found',
      label: 'New matches to act on',
      hint: 'Up to five posts at a time, then one with how many more there are.',
    },
    {
      id: 'match.deadline',
      label: 'Deadlines',
      hint: 'Three days before a qualified match closes, while nothing is done for it.',
    },
    ...(this.p.workspace.current()?.kind === 'Personal'
      ? []
      : [
          {
            id: 'action.review',
            label: 'Reviews',
            hint: 'When somebody asks for a review of an action.',
          },
        ]),
    {
      id: 'source.stopped',
      label: 'Sources that stopped',
      hint: 'When a source is paused because it can’t be read, or fails ten times in a row.',
    },
  ]);
}
