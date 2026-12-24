import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** One headline number. */
@Component({
  selector: 'pk-stat',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span class="label">{{ label() }}</span><span class="value">{{ value() }}</span>@if (note()) { <span class="label">{{ note() }}</span> }`,
  styles: `
    :host { display: grid; gap: 4px; background: var(--pk-surface); border: 1px solid var(--pk-border); border-block-start: 3px solid var(--pk-gold); border-radius: 8px; padding: 16px 20px; box-shadow: 0 1px 3px rgb(28 28 30 / 6%); }
    .label { color: var(--pk-text-muted); font-size: 0.875rem; }
    .value { font-size: 1.75rem; font-weight: 600; }
  `,
})
export class StatTile {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  readonly note = input<string>();
}

export interface BarItem {
  label: string;
  value: number;
  /** Formatted value, shown at the end of the bar. */
  text: string;
}

/** Horizontal bars for comparing one measure. Every value is printed, so nothing depends on hovering or colour. */
@Component({
  selector: 'pk-bars',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dl>
      @for (i of items(); track i.label) {
        <dt>{{ i.label }}</dt>
        <dd><span class="bar" [style.inline-size.%]="(i.value / max()) * 75"></span><span class="text">{{ i.text }}</span></dd>
      }
    </dl>
  `,
  styles: `
    dl { display: grid; grid-template-columns: minmax(64px, max-content) 1fr; gap: 12px; margin: 0; align-items: center; font-size: 0.875rem; }
    dd { margin: 0; display: flex; align-items: center; gap: 8px; }
    .bar { height: 20px; min-inline-size: 2px; background: var(--pk-accent); border-start-end-radius: 4px; border-end-end-radius: 4px; }
    .text { font-variant-numeric: tabular-nums; white-space: nowrap; }
  `,
})
export class BarList {
  readonly items = input.required<BarItem[]>();
  protected readonly max = computed(() => Math.max(1, ...this.items().map((i) => i.value)));
}
