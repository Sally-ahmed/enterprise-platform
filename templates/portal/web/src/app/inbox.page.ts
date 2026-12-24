import { ChangeDetectionStrategy, Component } from '@angular/core';
import { ApprovalInbox, TranslatePipe } from '@platform/ui-kit';

@Component({
  selector: 'app-inbox',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ApprovalInbox, TranslatePipe],
  template: `<div class="pk-page"><h1>{{ 'nav.inbox' | t }}</h1><section class="pk-card"><pk-approval-inbox /></section></div>`,
})
export class InboxPage {}
