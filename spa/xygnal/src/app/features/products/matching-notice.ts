import { Component, computed, inject, input } from '@angular/core';
import { Portfolio } from '@/portfolio';
import { CONFIG } from '@/core/ai';
import { formatNumber } from '@jagveerllc/platform/i18n';

/** Says why the AI model doesn't match posts now, for one product or for all of them. */
@Component({
  selector: 'app-matching-notice',
  template: `
    @if (problem(); as problem) {
      <p class="notice notice-info">
        {{ problem.text }} Until then, posts are matched by shared words.
        @if (problem.usage && p.workspace.accountUrl('usage'); as link) {
          <a class="link" [href]="link">View usage</a>
        }
        @if (problem.upgrade && p.workspace.accountUrl('upgrade'); as link) {
          <a class="link" [href]="link">Upgrade</a>
        }
      </p>
    }
  `,
})
export class MatchingNotice {
  readonly productId = input<string | null>(null);
  readonly p = inject(Portfolio);
  private readonly matching = inject(CONFIG).settings.ai.matching;
  readonly problem = computed(() => {
    const products = this.p
      .products()
      .filter((v) => !this.productId() || v.id === this.productId());
    const code = this.matching && products.find((v) => v.matchProblem)?.matchProblem;
    if (!code) return null;
    switch (code) {
      case 'usage-limit':
        return {
          text: 'AI matching waits until this workspace has usage again.',
          usage: true,
          upgrade: true,
        };
      case 'feature-not-included':
        return { text: 'AI matching waits for a plan that includes AI.', upgrade: true };
      case 'rate-limited':
        return {
          text: `AI matching goes on tomorrow, after ${formatNumber(this.matching!.dailyPosts)} posts today.`,
        };
      default:
        return { text: 'AI matching waits until a member connects a source again.' };
    }
  });
}
