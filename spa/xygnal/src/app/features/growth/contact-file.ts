import { Component, inject, input, output } from '@angular/core';
import { ToastService } from '@jagveerllc/platform/ui';
import { Portfolio } from '@/portfolio';
import { FileImport, FileResult, ImportFile } from '@/shared/file-import';

interface Row {
  name: string;
  email: string;
  source: string;
  consent: boolean;
}

@Component({
  selector: 'app-contact-file',
  imports: [FileImport],
  template: `
    <app-file-import [keys]="keys" [send]="send" (done)="imported($event)">
      Start with a header row. Each contact needs a name, an email and a source, which says how they
      got in touch.
      <p mapping class="hint">
        Permission is when and how someone opted into marketing emails. Leave it empty for everyone
        who didn’t. Stage is interested, evaluating, activated or closed.
      </p>
      <ng-template let-row>
        {{ row.name }} · {{ row.email }}
        @if (row.consent) {
          <span class="badge badge-success">Opted in</span>
        }
        <p class="text-note">{{ row.source }}</p>
      </ng-template>
      <p note class="text-note">
        Only add people who’ve been in touch with you about this product. Leave out people from
        public discussions.
      </p>
    </app-file-import>
  `,
})
export class ContactFile {
  private readonly p = inject(Portfolio);
  private readonly toast = inject(ToastService);
  readonly productId = input.required<string>();
  readonly done = output();
  readonly keys = ['name', 'email', 'source', 'stage', 'permission'];
  readonly send = ({ data, mapping, preview }: ImportFile) =>
    this.p.post<FileResult<Row>>('/contacts/import', {
      productId: this.productId(),
      data,
      mapping,
      preview,
    });

  imported({ created }: { created: number }) {
    this.toast.success(created === 1 ? '1 contact added.' : `${created} contacts added.`);
    this.done.emit();
  }
}
