import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { attachmentName, saveBlob } from '@jagveerllc/platform/ui';
import { Portfolio } from '@/portfolio';

/** `/w/:slug/settings/export`: a copy of the workspace's work to keep, for its Owners and Admins. */
@Component({
  selector: 'app-export-page',
  template: `<div class="page">
    <div class="page-header">
      <div>
        <h1 class="page-title">Export</h1>
        <p class="page-subtitle">
          Download a copy of {{ p.workspace.current()?.name }}, as files for a spreadsheet.
        </p>
      </div>
    </div>
    <section class="card">
      <p class="mb-4 text-sm text-fg-2">
        It has your products, matches, actions, results and contacts.
      </p>
      <button type="button" class="btn btn-secondary" [disabled]="saving()" (click)="download()">
        {{ saving() ? 'Preparing…' : 'Download ZIP' }}
      </button>
    </section>
  </div>`,
})
export class ExportPage {
  readonly p = inject(Portfolio);
  private readonly http = inject(HttpClient);
  readonly saving = signal(false);

  async download() {
    this.saving.set(true);
    try {
      const response = await firstValueFrom(
        this.http.get(this.p.base() + '/export', { responseType: 'blob', observe: 'response' })
      );
      saveBlob(response.body!, attachmentName(response, 'export.zip'));
    } catch {
      /* The toast says why. */
    } finally {
      this.saving.set(false);
    }
  }
}
