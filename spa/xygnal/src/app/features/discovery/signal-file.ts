import { Component, inject, input, output } from '@angular/core';
import { ToastService } from '@jagveerllc/platform/ui';
import { Portfolio } from '@/portfolio';
import { FileImport, ImportFile } from '@/shared/file-import';
import { ImportResult } from './discovery';

@Component({
  selector: 'app-signal-file',
  imports: [FileImport],
  template: `
    <app-file-import json [keys]="keys" [send]="send" (done)="imported($event)">
      Use a header row for CSV, or an array of objects for JSON. Each observation needs a title.
      <p mapping class="hint">
        Use YYYY-MM-DD for deadlines. A stable key or URL identifies revisions. Set withdrawn to
        true to remove a signal by key or URL.
      </p>
      <ng-template let-row>
        {{ row.withdrawn ? 'Withdraw · ' : '' }}{{ row.title || row.url }}
        @if (row.deadline) {
          · {{ row.deadline }}
        }
        <p class="text-note">{{ row.text }}</p>
      </ng-template>
      <p note class="text-note">
        Only add material you have permission to store and share. Workspace members and permitted
        assistants can read imported observations.
      </p>
    </app-file-import>
  `,
})
export class SignalFile {
  private readonly p = inject(Portfolio);
  private readonly toast = inject(ToastService);
  readonly productId = input.required<string>();
  readonly done = output<string>();
  readonly keys = ['title', 'text', 'deadline', 'url', 'key', 'withdrawn'];
  readonly send = (file: ImportFile) =>
    this.p.post<ImportResult>('/imports', { productId: this.productId(), ...file });

  imported({ created, updated }: { created: number; updated?: number }) {
    this.toast.success(`Import complete. ${created} new, ${updated} changed.`);
    this.done.emit(this.productId());
  }
}
