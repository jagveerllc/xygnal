import { NgTemplateOutlet } from '@angular/common';
import {
  booleanAttribute,
  Component,
  contentChild,
  inject,
  input,
  output,
  signal,
  TemplateRef,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ToastService, trackUnsavedChanges } from '@jagveerllc/platform/ui';

/** A file as the API takes it. */
export interface ImportFile {
  format: 'csv' | 'json';
  data: string;
  /** What its columns are called, where that isn't the field's own name. */
  mapping: Record<string, string>;
  preview: boolean;
}

export interface FileResult<T> {
  created: number;
  updated?: number;
  duplicates: number;
  errors: { row: number; message: string }[];
  items: T[];
}

/**
 * Imports a file in two steps: what it would do, then the import. The content says what the file needs, `[mapping]` says
 * more about its columns, and a template shows one row of the preview.
 */
@Component({
  selector: 'app-file-import',
  imports: [FormsModule, NgTemplateOutlet],
  template: `
    <form class="grid gap-4" (ngSubmit)="run()">
      <fieldset [disabled]="busy() || !!preview()" class="space-y-3">
        <label class="block"
          ><span class="label">{{ json() ? 'CSV or JSON file' : 'CSV file' }}</span>
          <input
            class="input py-1.5 file:mr-3 file:text-accent-fg"
            type="file"
            [accept]="json() ? '.csv,.json,text/csv,application/json' : '.csv,text/csv'"
            #fileInput
            (change)="read(fileInput.files?.[0])"
          />
          <span class="hint block">Up to 250 rows or 1 MiB. <ng-content /></span>
        </label>
        <details>
          <summary class="cursor-pointer">Map columns</summary>
          <p class="hint">Enter the corresponding column name from your file.</p>
          @for (key of keys(); track key) {
            <label class="grid gap-2 grid-cols-[6rem_1fr] items-center mt-2">
              <span class="capitalize">{{ key }}</span><input
                class="input"
                [name]="key"
                [placeholder]="key"
                [(ngModel)]="mapping[key]"
              />
            </label>
          }
          <ng-content select="[mapping]" />
        </details>
      </fieldset>
      @if (preview(); as v) {
        <div class="grid gap-2" role="status">
          <h3 class="section-title">Preview</h3>
          <p>
            {{ v.created }} new
            @if (v.updated !== undefined) {
              · {{ v.updated }} changed
            }
            · {{ v.duplicates }} {{ v.duplicates === 1 ? 'duplicate' : 'duplicates' }}
          </p>
          @if (v.errors.length) {
            <div class="notice notice-warning max-h-32 overflow-auto">
              @for (row of v.errors; track $index) {
                <p>Row {{ row.row }} · {{ row.message }}</p>
              }
            </div>
          }
          <ul class="divide-y divide-line max-h-52 overflow-auto">
            @for (row of v.items; track $index) {
              <li class="py-2">
                <ng-container
                  [ngTemplateOutlet]="rowTemplate()"
                  [ngTemplateOutletContext]="{ $implicit: row }"
                />
              </li>
            }
          </ul>
        </div>
      }
      <ng-content select="[note]" />
      <div class="flex flex-wrap gap-2">
        @if (preview()) {
          <button
            class="btn btn-secondary"
            type="button"
            [disabled]="busy()"
            (click)="preview.set(null)"
          >
            Edit
          </button>
        }
        <button
          type="submit"
          class="btn btn-primary"
          [disabled]="busy() || !data || !!preview()?.errors?.length"
        >
          {{ busy() ? 'Checking…' : preview() ? 'Confirm import' : 'Preview import' }}
        </button>
      </div>
    </form>
  `,
})
export class FileImport<T> {
  private readonly toast = inject(ToastService);
  readonly keys = input.required<string[]>();
  readonly json = input(false, { transform: booleanAttribute });
  /** Sends the file, and throws when it is refused. */
  readonly send = input.required<(file: ImportFile) => Promise<FileResult<T>>>();
  readonly done = output<FileResult<T>>();
  protected readonly rowTemplate = contentChild.required(TemplateRef);
  readonly preview = signal<FileResult<T> | null>(null);
  readonly busy = signal(false);
  protected readonly mapping: Record<string, string> = {};
  protected data = '';
  private format: ImportFile['format'] = 'csv';

  constructor() {
    trackUnsavedChanges(() => !!this.data);
  }

  async read(file?: File) {
    this.data = '';
    if (!file) return;
    if (file.size > 1048576) {
      this.toast.error('Choose a file no larger than 1 MiB.');
      return;
    }
    this.busy.set(true);
    this.format = file.name.toLowerCase().endsWith('.json') ? 'json' : 'csv';
    try {
      this.data = await file.text();
    } catch {
      this.toast.error('Couldn’t read this file.');
    } finally {
      this.busy.set(false);
    }
  }

  async run() {
    if (this.busy() || !this.data) return;
    this.busy.set(true);
    const mapping = Object.fromEntries(Object.entries(this.mapping).filter(([, v]) => v.trim()));
    const preview = !this.preview();
    try {
      const { data, format } = this;
      const result = await this.send()({ format, data, mapping, preview });
      if (preview || result.errors.length) this.preview.set(result);
      else {
        this.data = '';
        this.done.emit(result);
      }
    } catch {
      /* The error interceptor shows it. The file and the preview stay. */
    } finally {
      this.busy.set(false);
    }
  }
}
