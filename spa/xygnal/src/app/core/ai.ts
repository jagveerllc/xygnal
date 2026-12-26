import { computed, inject, Injectable } from '@angular/core';
import { platformConfigToken } from '@jagveerllc/platform/config';
import { AiModel, AiModelChoice, Workspaces } from '@jagveerllc/platform/shell';

/** `settings.ai` of the API's configuration. */
export const CONFIG = platformConfigToken<{
  ai: {
    /** Null when the operator runs the model, or somebody that the server can't name. */
    provider: string | null;
    /** With the most that one question to each model, and one text it drafts, can cost. */
    models: (AiModel & { maxCostUsd: number; draftCostUsd: number })[];
    /** Null when the installation matches posts by words only. */
    matching: { dailyPosts: number; thousandPostsUsd: number } | null;
  };
}>();

/** What the AI model can write for the person in the current workspace. */
@Injectable({ providedIn: 'root' })
export class Ai {
  private readonly workspaces = inject(Workspaces);
  private readonly settings = inject(CONFIG).settings.ai;
  private readonly models = this.settings.models;
  private readonly choice = inject(AiModelChoice);
  private readonly model = computed(() => this.models.find((m) => m.id === this.choice.selected()));
  /** Who gets what the person sends, at the end of a sentence. */
  readonly recipient = this.settings.provider ?? 'the AI model of this installation';
  readonly drafts = computed(
    () => this.models.length > 0 && this.workspaces.canEdit() && this.workspaces.hasFeature('ai')
  );
  /** The most that a draft, or a question, takes from the workspace's usage with the chosen model. */
  readonly draftCost = computed(() => dollars(this.model()?.draftCostUsd ?? 0));
  readonly questionCost = computed(() => dollars(this.model()?.maxCostUsd ?? 0));
  /** The model to send with a request. */
  readonly requested = this.choice.requested;
}

/** An amount to show, rounded up to the cent. */
export function dollars(usd: number): string {
  return (Math.ceil(usd * 100 - 1e-9) / 100).toFixed(2);
}
