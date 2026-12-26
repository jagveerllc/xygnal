import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { load } from '@/core/load';
import { Portfolio } from '@/portfolio';

export interface Feed {
  title: string;
  feed: string;
}

/** Sites with a feed for each tag. A tag is one word, or a few joined by hyphens. */
export const tagged = [
  {
    name: 'Stack Overflow',
    feed: (tag: string) => `https://stackoverflow.com/feeds/tag?tagnames=${tag}&sort=newest`,
  },
  { name: 'DEV', feed: (tag: string) => `https://dev.to/feed/tag/${tag.replaceAll('-', '')}` },
  {
    name: 'Mastodon',
    feed: (tag: string) => `https://mastodon.social/tags/${tag.replaceAll('-', '')}.rss`,
  },
  { name: 'WordPress.com', feed: (tag: string) => `https://wordpress.com/tag/${tag}/feed/` },
];

/** Feeds that fit the product, and those of a tag. Choosing one only fills in the form. */
@Component({
  selector: 'app-find-feed',
  imports: [FormsModule],
  template: `
    @if (suggestions.result()?.length) {
      <h3 class="font-medium">Suggested for {{ product() }}</h3>
      <ul class="my-2 divide-y divide-line">
        @for (feed of suggestions.result(); track feed.feed) {
          <li class="flex items-start justify-between gap-3 py-2">
            <span class="min-w-0">
              {{ feed.title }}
              <span class="block text-note">{{ feed.text }}</span>
            </span>
            <button type="button" class="btn btn-secondary btn-sm" (click)="chosen.emit(feed)">
              Choose <span class="sr-only">{{ feed.title }}</span>
            </button>
          </li>
        }
      </ul>
    }
    <form class="flex flex-wrap items-end gap-2" (ngSubmit)="follow()">
      <label class="flex-1 min-w-32"
        ><span class="label">Follow a tag</span
        ><input
          class="input"
          name="tag"
          maxlength="50"
          placeholder="invoicing"
          [ngModel]="tag()"
          (ngModelChange)="tag.set($event)"
      /></label>
      <label
        ><span class="label">On</span
        ><select class="select" name="site" [ngModel]="site()" (ngModelChange)="site.set($event)">
          @for (s of sites; track s.name; let i = $index) {
            <option [ngValue]="i">{{ s.name }}</option>
          }
        </select></label
      >
      <button type="submit" class="btn btn-secondary" [disabled]="!word()">Choose tag</button>
    </form>
  `,
})
export class FindFeed {
  readonly productId = input.required<string>();
  readonly chosen = output<Feed>();
  private readonly p = inject(Portfolio);
  readonly sites = tagged;
  readonly tag = signal('');
  readonly site = signal(0);
  readonly product = computed(() => this.p.name(this.productId()));
  /** What is left when it is written like a tag: in lower case, without `#`, and with hyphens for spaces. */
  readonly word = computed(() =>
    this.tag()
      .toLowerCase()
      .trim()
      .replace(/\s+/g, '-')
      .replace(/[^\p{L}\p{N}.+-]/gu, '')
  );
  readonly suggestions = load(() =>
    this.p.get<(Feed & { text: string })[]>('/sources/suggestions', {
      productId: this.productId(),
    })
  );

  follow() {
    if (!this.word()) return;
    const site = this.sites[this.site()];
    this.chosen.emit({
      title: `${this.word()} on ${site.name}`,
      feed: site.feed(encodeURIComponent(this.word())),
    });
  }
}
