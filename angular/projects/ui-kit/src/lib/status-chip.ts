import { ChangeDetectionStrategy, Component, input } from '@angular/core';

export type StatusTone = 'good' | 'bad' | 'wait' | 'neutral';

/** Status pill. The text always says the status, so colour is never the only signal. */
@Component({
  selector: 'pk-status',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span [class]="tone()">{{ label() }}</span>`,
  styles: `
    span { display: inline-block; padding: 3px 10px; border-radius: 99px; font-size: 0.75rem; font-weight: 600; white-space: nowrap; color: var(--pk-text-muted); background: var(--pk-neutral-bg); }
    .good { color: var(--pk-good); background: var(--pk-good-bg); }
    .bad { color: var(--pk-bad); background: var(--pk-bad-bg); }
    .wait { color: var(--pk-wait); background: var(--pk-wait-bg); }
  `,
})
export class StatusChip {
  readonly tone = input.required<StatusTone>();
  readonly label = input.required<string>();
}
