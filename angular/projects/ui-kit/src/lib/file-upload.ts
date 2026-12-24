import { HttpClient, HttpContext } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, model, signal } from '@angular/core';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatProgressBar } from '@angular/material/progress-bar';
import { ErrorMessages, HANDLE_ERROR_LOCALLY } from './http';
import { LanguageService, TranslatePipe } from './language';
import { UploadedFile } from './models';

/** Uploads to the shared files service. Send the ids to your API, which links them to the record. */
@Component({
  selector: 'pk-file-upload',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButton, MatIconButton, MatIcon, MatProgressBar, TranslatePipe],
  template: `
    <input #picker type="file" multiple hidden [accept]="accept" (change)="add(picker.files); picker.value = ''" />
    <div class="drop" [class.over]="over()" (dragover)="$event.preventDefault(); over.set(true)" (dragleave)="over.set(false)" (drop)="dropped($event)">
      <button matButton="outlined" type="button" (click)="picker.click()"><mat-icon>upload_file</mat-icon>{{ 'kit.file.choose' | t }}</button>
      <span class="hint">{{ 'kit.file.hint' | t: { max: maxMegabytes() } }}</span>
    </div>
    <ul>
      @for (f of files(); track f.id) {
        <li><mat-icon>description</mat-icon><span class="name">{{ f.fileName }}</span><span class="hint">{{ sizeOf(f.size) }}</span>
          <button matIconButton type="button" (click)="remove(f)" [attr.aria-label]="'kit.file.remove' | t: { name: f.fileName }"><mat-icon>close</mat-icon></button></li>
      }
      @for (name of uploading(); track $index) {
        <li><span>{{ 'kit.file.uploading' | t: { name } }}</span><mat-progress-bar mode="indeterminate" /></li>
      }
      @for (e of errors(); track $index) { <li class="error" role="alert">{{ e }}</li> }
    </ul>
  `,
  styles: `
    .drop { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; padding: 16px; border: 1px dashed var(--pk-text-muted); border-radius: 8px; }
    .over { border-color: var(--pk-accent); background: var(--pk-neutral-bg); }
    .hint { color: var(--pk-text-muted); font-size: 0.8125rem; }
    ul { list-style: none; margin: 8px 0 0; padding: 0; }
    li { display: flex; align-items: center; gap: 8px; min-height: 40px; }
    .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    li button { margin-inline-start: auto; }
    mat-progress-bar { flex: 1; min-width: 60px; }
    .error { color: var(--pk-bad); }
  `,
})
export class FileUpload {
  readonly files = model<UploadedFile[]>([]);
  readonly maxMegabytes = input(20);
  /** True while a file is on its way. Disable saving until it is false, or the file is left out. */
  readonly busy = computed(() => this.uploading().length > 0);
  protected readonly accept = '.pdf,.png,.jpg,.jpeg,.docx,.xlsx';
  protected readonly over = signal(false);
  protected readonly uploading = signal<string[]>([]);
  protected readonly errors = signal<string[]>([]);
  private readonly http = inject(HttpClient);
  private readonly messages = inject(ErrorMessages);
  private readonly language = inject(LanguageService);

  protected dropped(e: DragEvent): void {
    e.preventDefault();
    this.over.set(false);
    this.add(e.dataTransfer?.files ?? null);
  }

  protected add(list: FileList | null): void {
    this.errors.set([]);
    for (const file of Array.from(list ?? [])) this.upload(file);
  }

  protected remove(f: UploadedFile): void {
    // The record drops it when saved; files that were never linked are cleaned up by the service.
    this.files.update((all) => all.filter((x) => x.id !== f.id));
  }

  protected sizeOf(bytes: number): string {
    return bytes < 1024 * 1024
      ? this.language.number(Math.max(1, Math.round(bytes / 1024))) + ' KB'
      : this.language.number(bytes / 1024 / 1024, { maximumFractionDigits: 1 }) + ' MB';
  }

  private upload(file: File): void {
    if (file.size > this.maxMegabytes() * 1024 * 1024) {
      this.fail(file.name, this.language.t('error.file_too_large'));
      return;
    }
    const body = new FormData();
    body.append('file', file);
    this.uploading.update((u) => [...u, file.name]);
    this.http
      .post<UploadedFile>('/platform/files/api/files', body, { context: new HttpContext().set(HANDLE_ERROR_LOCALLY, true) })
      .subscribe({
        next: (f) => {
          this.finished(file.name);
          this.files.update((all) => [...all, f]);
        },
        error: (e: unknown) => {
          this.finished(file.name);
          this.fail(file.name, this.messages.describe(e));
        },
      });
  }

  private finished(name: string): void {
    this.uploading.update((u) => {
      const at = u.indexOf(name);
      return u.filter((_, i) => i !== at);
    });
  }

  private fail(name: string, reason: string): void {
    this.errors.update((all) => [...all, `${name}: ${reason}`]);
  }
}
