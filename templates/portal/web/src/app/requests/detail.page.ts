import { HttpClient, httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, effect, inject, input } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { ApprovalActions, ApprovalTimeline, LanguageService, StatusChip, TranslatePipe, downloadFile } from '@platform/ui-kit';
import { API, RequestDetail, TONES } from './models';

const REFRESH_MS = 3000;

@Component({
  selector: 'app-request-detail',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ApprovalActions, ApprovalTimeline, MatButton, MatIcon, RouterLink, StatusChip, TranslatePipe],
  template: `
    @if (detail.hasValue()) {
      @let d = detail.value();
      <div class="pk-page">
        <div class="pk-page-head">
          <div><h1>{{ d.request.title }}</h1><span class="pk-muted">{{ d.request.number }}</span></div>
          <pk-status [tone]="tones[d.request.status]" [label]="'status.' + d.request.status | t" />
        </div>
        <div class="columns">
          <section class="pk-card">
            <dl>
              <dt>{{ 'request.requester' | t }}</dt><dd>{{ d.request.requesterName }}</dd>
              <dt>{{ 'request.department' | t }}</dt><dd>{{ 'department.' + d.request.department | t }}</dd>
              <dt>{{ 'request.amount' | t }}</dt><dd>{{ language.number(d.request.amount, { minimumFractionDigits: 2 }) }}</dd>
              <dt>{{ 'request.created' | t }}</dt><dd>{{ language.date(d.request.createdAt) }}</dd>
              <dt>{{ 'request.justification' | t }}</dt><dd class="long">{{ d.request.justification }}</dd>
            </dl>
            @if (d.attachments.length) {
              <h2>{{ 'request.attachments' | t }}</h2>
              @for (a of d.attachments; track a.fileId) {
                <button matButton (click)="download(a.fileId, a.fileName)"><mat-icon>description</mat-icon>{{ a.fileName }}</button>
              }
            }
            @if (d.canEdit) { <div class="pk-actions"><a matButton="filled" [routerLink]="['/requests', d.request.id, 'edit']">{{ 'request.change' | t }}</a></div> }
          </section>
          @if (d.approvalId) {
            <section class="pk-card">
              <h2>{{ 'request.approval' | t }}</h2>
              @if (d.approval) {
                <pk-approval-timeline [approval]="d.approval" />
                <pk-approval-actions [approvalId]="d.approvalId" (decided)="detail.reload()" />
              } @else { <p class="pk-muted" role="status">{{ 'request.sending' | t }}</p> }
            </section>
          }
        </div>
      </div>
    }
  `,
  styles: `
    .columns { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(360px, 100%), 1fr)); gap: 20px; align-items: start; }
    dl { display: grid; grid-template-columns: max-content 1fr; gap: 10px 20px; margin: 0 0 20px; }
    dt { color: var(--pk-text-muted); }
    dd { margin: 0; }
    .long { white-space: pre-wrap; overflow-wrap: anywhere; }
  `,
})
export class DetailPage {
  readonly id = input.required<string>();
  protected readonly language = inject(LanguageService);
  protected readonly tones = TONES;
  private readonly http = inject(HttpClient);
  protected readonly detail = httpResource<RequestDetail>(() => `${API}/${this.id()}`);

  constructor() {
    // Submitting and deciding finish in the background, so look again until this page has caught up.
    effect((onCleanup) => {
      if (!this.detail.hasValue()) return;
      const { approval, approvalId, request } = this.detail.value();
      const behind = approvalId !== null && request.status === 'InApproval' && approval?.status !== 'Pending';
      if (!behind) return;
      const timer = setTimeout(() => this.detail.reload(), REFRESH_MS);
      onCleanup(() => clearTimeout(timer));
    });
  }

  protected download(fileId: string, name: string): void {
    downloadFile(this.http, `${API}/${this.id()}/attachments/${fileId}`, undefined, name);
  }
}
