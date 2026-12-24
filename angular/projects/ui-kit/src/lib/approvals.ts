import { HttpClient, HttpContext } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, Injectable, OnInit, inject, input, output, signal, viewChild } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialog, MatDialogActions, MatDialogContent, MatDialogRef, MatDialogTitle } from '@angular/material/dialog';
import { MatError, MatFormField, MatHint, MatLabel } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatInput } from '@angular/material/input';
import { DataTable, RowAction, TableColumn } from './data-table';
import { HANDLE_ERROR_LOCALLY } from './http';
import { LanguageService, TranslatePipe } from './language';
import { Approval, ApprovalDecision, ApprovalStep } from './models';

const URL = '/platform/approvals/api';

/** Every step with who decided, when and why. */
@Component({
  selector: 'pk-approval-timeline',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatIcon, TranslatePipe],
  template: `
    <ol>
      @for (s of approval().steps; track s.order) {
        <li [class]="s.decision ?? (isCurrent(s) ? 'current' : 'later')">
          <mat-icon aria-hidden="true">{{ iconOf(s) }}</mat-icon>
          <div>
            <strong>{{ language.pick({ en: s.nameEn, ar: s.nameAr }) }}</strong>
            @if (s.decision) {
              <p>{{ 'kit.approval.' + s.decision | t }} · {{ s.decidedBy }} · {{ language.date(s.decidedAt, true) }}</p>
              @if (s.comment) { <blockquote>{{ s.comment }}</blockquote> }
            } @else if (isCurrent(s)) {
              <p>{{ 'kit.approval.waiting' | t: { who: s.assigneeName ?? language.pick({ en: s.nameEn, ar: s.nameAr }) } }}</p>
            } @else {
              <p>{{ (approval().status === 'Pending' ? 'kit.approval.next' : 'kit.approval.skipped') | t }}</p>
            }
          </div>
        </li>
      }
    </ol>
  `,
  styles: `
    ol { list-style: none; margin: 0; padding: 0; }
    li { display: flex; gap: 12px; padding-bottom: 20px; position: relative; }
    li:not(:last-child)::before { content: ''; position: absolute; inset-inline-start: 11px; top: 28px; bottom: 4px; width: 2px; background: var(--pk-border); }
    p { margin: 2px 0 0; font-size: 0.875rem; color: var(--pk-text-muted); }
    blockquote { margin: 8px 0 0; padding: 8px 12px; border-inline-start: 3px solid var(--pk-border); font-size: 0.875rem; white-space: pre-wrap; overflow-wrap: anywhere; }
    mat-icon { flex: none; color: var(--pk-text-muted); }
    .Approve mat-icon { color: var(--pk-good); }
    .Reject mat-icon { color: var(--pk-bad); }
    .Return mat-icon, .current mat-icon { color: var(--pk-wait); }
  `,
})
export class ApprovalTimeline {
  readonly approval = input.required<Approval>();
  protected readonly language = inject(LanguageService);

  protected isCurrent(s: ApprovalStep): boolean {
    return this.approval().status === 'Pending' && s.order === this.approval().currentStep;
  }

  protected iconOf(s: ApprovalStep): string {
    switch (s.decision) {
      case 'Approve': return 'check_circle';
      case 'Reject': return 'cancel';
      case 'Return': return 'undo';
      default: return this.isCurrent(s) ? 'schedule' : 'radio_button_unchecked';
    }
  }
}

/** Approve, reject or return. Shows nothing unless the signed-in user can act now. */
@Component({
  selector: 'pk-approval-actions',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButton, MatError, MatFormField, MatHint, MatInput, MatLabel, TranslatePipe],
  template: `
    @if (approval()?.canDecide) {
      <mat-form-field appearance="outline">
        <mat-label>{{ 'kit.approval.comment' | t }}</mat-label>
        <textarea matInput rows="3" maxlength="1000" [value]="comment()" (input)="comment.set($any($event.target).value); missing.set(false)"></textarea>
        <mat-hint>{{ 'kit.approval.commentHint' | t }}</mat-hint>
      </mat-form-field>
      @if (missing()) { <mat-error role="alert">{{ 'error.comment_required' | t }}</mat-error> }
      <div class="pk-actions">
        <button matButton="filled" [disabled]="busy()" (click)="decide('Approve')">{{ 'kit.approval.do.Approve' | t }}</button>
        <button matButton="outlined" [disabled]="busy()" (click)="decide('Return')">{{ 'kit.approval.do.Return' | t }}</button>
        <button matButton="outlined" class="reject" [disabled]="busy()" (click)="decide('Reject')">{{ 'kit.approval.do.Reject' | t }}</button>
      </div>
    }
  `,
  styles: `
    :host { display: grid; gap: 12px; }
    .reject { color: var(--pk-bad); }
  `,
})
export class ApprovalActions implements OnInit {
  readonly approvalId = input.required<string>();
  readonly decided = output<Approval>();
  protected readonly approval = signal<Approval | null>(null);
  protected readonly comment = signal('');
  protected readonly missing = signal(false);
  protected readonly busy = signal(false);
  private readonly http = inject(HttpClient);

  ngOnInit(): void {
    this.http.get<Approval>(`${URL}/requests/${this.approvalId()}`).subscribe((a) => this.approval.set(a));
  }

  protected decide(decision: ApprovalDecision): void {
    if (decision !== 'Approve' && !this.comment().trim()) {
      this.missing.set(true);
      return;
    }
    this.busy.set(true);
    const body = { decision, comment: this.comment(), version: this.approval()!.version };
    this.http.post<Approval>(`${URL}/requests/${this.approvalId()}/decision`, body).subscribe({
      next: (a) => {
        this.approval.set(a);
        this.busy.set(false);
        this.decided.emit(a);
      },
      error: () => this.busy.set(false),
    });
  }
}

/** What the decision window needs. */
export interface DecisionRequest {
  approval: Approval;
  decision: ApprovalDecision;
}

/** Confirms one decision from a list row. Rejecting and returning need a comment. Closes with true when saved. */
@Component({
  selector: 'pk-decision-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButton, MatDialogActions, MatDialogContent, MatDialogTitle, MatFormField, MatInput, MatLabel, TranslatePipe],
  template: `
    <h2 mat-dialog-title>{{ 'kit.approval.do.' + data.decision | t }}</h2>
    <mat-dialog-content>
      <p><bdi>{{ data.approval.reference }}</bdi> · <bdi>{{ data.approval.title }}</bdi></p>
      <mat-form-field appearance="outline">
        <mat-label>{{ 'kit.approval.comment' | t }}</mat-label>
        <textarea matInput rows="3" maxlength="1000" [required]="needsComment" [value]="comment()" (input)="comment.set($any($event.target).value)"></textarea>
      </mat-form-field>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button matButton (click)="dialog.close(false)">{{ 'kit.cancel' | t }}</button>
      <button matButton="filled" [disabled]="busy() || (needsComment && !comment().trim())" (click)="save()">{{ 'kit.approval.do.' + data.decision | t }}</button>
    </mat-dialog-actions>
  `,
  styles: `mat-form-field { width: 100%; }`,
})
export class DecisionDialog {
  protected readonly data = inject<DecisionRequest>(MAT_DIALOG_DATA);
  protected readonly dialog = inject<MatDialogRef<DecisionDialog, boolean>>(MatDialogRef);
  protected readonly needsComment = this.data.decision !== 'Approve';
  protected readonly comment = signal('');
  protected readonly busy = signal(false);
  private readonly http = inject(HttpClient);

  protected save(): void {
    this.busy.set(true);
    const { approval, decision } = this.data;
    this.http.post(`${URL}/requests/${approval.id}/decision`, { decision, comment: this.comment(), version: approval.version }).subscribe({
      next: () => this.dialog.close(true),
      error: () => this.busy.set(false),
    });
  }
}

/** Number of requests waiting for the signed-in user, for menu badges. */
@Injectable({ providedIn: 'root' })
export class PendingApprovals {
  private readonly http = inject(HttpClient);
  readonly count = signal(0);

  constructor() {
    this.refresh();
    const timer = setInterval(() => document.visibilityState === 'visible' && this.refresh(), 30_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  refresh(): void {
    this.http
      .get<{ count: number }>(`${URL}/inbox/count`, { context: new HttpContext().set(HANDLE_ERROR_LOCALLY, true) })
      .subscribe({ next: (r) => this.count.set(r.count), error: () => undefined });
  }
}

/** Checker's list: requests from every portal waiting for the signed-in user, with Approve and Reject on each row. */
@Component({
  selector: 'pk-approval-inbox',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DataTable],
  template: `<pk-data-table #table [url]="url" [columns]="columns" [actions]="actions" [searchable]="false" />`,
})
export class ApprovalInbox {
  private readonly table = viewChild.required<DataTable<Approval>>('table');
  private readonly dialog = inject(MatDialog);
  private readonly pending = inject(PendingApprovals);
  private readonly language = inject(LanguageService);
  protected readonly url = `${URL}/inbox`;

  protected readonly columns: TableColumn<Approval>[] = [
    { key: 'reference', text: 'kit.approval.reference', value: (r) => r.reference, link: (r) => r.link ?? '/' },
    { key: 'requester', text: 'kit.approval.requester', value: (r) => r.requester.name },
    { key: 'title', text: 'kit.approval.title', long: true, value: (r) => r.title },
    { key: 'createdAt', text: 'kit.approval.date', value: (r, l) => l.date(r.createdAt, true) },
    { key: 'step', text: 'kit.approval.step', value: (r, l) => stepName(r, l), tone: () => 'wait' },
  ];

  protected readonly actions: RowAction<Approval>[] = [
    { text: 'kit.approval.do.Approve', icon: 'check', kind: 'approve', run: (r) => this.decide(r, 'Approve') },
    { text: 'kit.approval.do.Reject', icon: 'close', kind: 'reject', run: (r) => this.decide(r, 'Reject') },
    { text: 'kit.approval.do.Return', icon: 'undo', kind: 'menu', run: (r) => this.decide(r, 'Return') },
  ];

  private decide(approval: Approval, decision: ApprovalDecision): void {
    this.dialog
      .open<DecisionDialog, DecisionRequest, boolean>(DecisionDialog, { data: { approval, decision }, width: '440px', direction: this.language.dir() })
      .afterClosed()
      .subscribe((saved) => {
        // Also refresh after a cancel: the row may have been refused because someone else acted first.
        this.table().reload();
        if (saved) this.pending.refresh();
      });
  }
}

function stepName(r: Approval, l: LanguageService): string {
  const s = r.steps.find((x) => x.order === r.currentStep);
  return s ? l.pick({ en: s.nameEn, ar: s.nameAr }) : '';
}
