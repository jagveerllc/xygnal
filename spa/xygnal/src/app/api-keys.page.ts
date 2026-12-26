import { Component, computed, inject } from '@angular/core';
import { ApiKeyPermission, ApiKeysPage } from '@jagveerllc/platform/accounts';
import { Workspaces } from '@jagveerllc/platform/shell';

@Component({
  selector: 'app-xygnal-api-keys-page',
  imports: [ApiKeysPage],
  template: `
    <app-api-keys-page
      [permissions]="permissions()"
      example="/api/workspaces/{slug}/products"
      feature="agents"
      description="Keys act as you in this workspace. They can’t view private contacts, approve actions or send messages."
    />
  `,
})
export class XygnalApiKeysPage {
  private readonly workspaces = inject(Workspaces);

  protected readonly permissions = computed<ApiKeyPermission[]>(() => {
    const disabled = !this.workspaces.canEdit();
    return [
      {
        id: 'read',
        label: 'Read',
        description: 'See products, source health, opportunities and results.',
        required: true,
      },
      {
        id: 'triage',
        label: 'Triage',
        description: 'Add signals, review opportunities and record decisions.',
        disabled,
      },
      {
        id: 'drafts',
        label: 'Draft',
        description: 'Prepare actions for human review.',
        disabled,
      },
      { id: 'outcomes', label: 'Outcomes', description: 'Record manual results.', disabled },
    ];
  });
}
