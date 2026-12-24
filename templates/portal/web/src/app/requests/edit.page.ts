import { HttpClient, httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { Router } from '@angular/router';
import { DynamicForm, FileUpload, FormValue, TranslatePipe, UploadedFile } from '@platform/ui-kit';
import { firstValueFrom } from 'rxjs';
import { API, FIELDS, RequestDetail } from './models';

@Component({
  selector: 'app-request-edit',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DynamicForm, FileUpload, MatButton, TranslatePipe],
  template: `
    <div class="pk-page">
      <h1>{{ (id() ? 'request.edit' : 'request.new') | t }}</h1>
      <section class="pk-card">
        <pk-form #form [fields]="fields" [value]="value()" (submitted)="save($event)">
          <h2>{{ 'request.attachments' | t }}</h2>
          <pk-file-upload #upload [(files)]="files" />
          <div class="pk-actions">
            <button matButton="filled" type="button" [disabled]="busy() || upload.busy()" (click)="thenSubmit = true; form.submit()">{{ 'request.submit' | t }}</button>
            <button matButton="outlined" type="button" [disabled]="busy() || upload.busy()" (click)="thenSubmit = false; form.submit()">{{ 'request.saveDraft' | t }}</button>
          </div>
        </pk-form>
      </section>
    </div>
  `,
})
export class EditPage {
  /** From the route; missing on the "new" page. */
  readonly id = input<string>();
  protected readonly fields = FIELDS;
  protected readonly busy = signal(false);
  protected thenSubmit = false;
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  private readonly existing = httpResource<RequestDetail>(() => (this.id() ? `${API}/${this.id()}` : undefined));
  private readonly loaded = computed(() => (this.existing.hasValue() ? this.existing.value() : undefined));
  protected readonly value = computed((): FormValue => {
    const d = this.loaded();
    if (!d) return {};
    return { title: d.request.title, department: d.request.department, amount: d.request.amount, justification: d.request.justification };
  });
  protected readonly files = linkedSignal<UploadedFile[]>(
    () => this.loaded()?.attachments.map((a) => ({ id: a.fileId, fileName: a.fileName, size: a.size })) ?? [],
  );

  protected async save(form: FormValue): Promise<void> {
    this.busy.set(true);
    try {
      const version = this.loaded()?.version ?? 0;
      const body = { ...form, attachmentIds: this.files().map((f) => f.id), version };
      let id = this.id();
      if (id) await firstValueFrom(this.http.put(`${API}/${id}`, body));
      else id = String((await firstValueFrom(this.http.post<{ id: number }>(API, body))).id);
      if (this.thenSubmit) await firstValueFrom(this.http.post(`${API}/${id}/submit`, { version: version + 1 }));
      await this.router.navigate(['/requests', id]);
    } catch {
      // The library has already shown the message; keep the form so nothing typed is lost.
    } finally {
      this.busy.set(false);
    }
  }
}
