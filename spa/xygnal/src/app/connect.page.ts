import { Component } from '@angular/core';
import { ConnectPage } from '@jagveerllc/platform/shell';

@Component({
  selector: 'app-connect-assistant-page',
  imports: [ConnectPage],
  template: `
    <app-connect-page
      subtitle="Review opportunities and prepare drafts with your assistant."
      access="Your assistant can read products, source health, opportunities and results in the chosen workspace."
      permissions="You can allow triage, drafts and outcome recording separately. Contacts, approval and sending stay inside Xygnal."
      example="Find open opportunities for our game. Suggest a next step and link the evidence."
    />
  `,
})
export class ConnectAssistantPage {}
