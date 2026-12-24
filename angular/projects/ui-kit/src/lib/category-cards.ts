import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { MatIcon } from '@angular/material/icon';
import { Params, RouterLink } from '@angular/router';
import { TranslatePipe } from './language';

export interface Category {
  /** Text key for the name. */
  text: string;
  /** Text key for the line underneath. */
  description: string;
  icon: string;
  link: string;
  queryParams?: Params;
}

/** Row of large choices. The selected, hovered or focused card turns maroon. */
@Component({
  selector: 'pk-category-cards',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatIcon, RouterLink, TranslatePipe],
  template: `
    @for (c of items(); track c.text) {
      <a [routerLink]="c.link" [queryParams]="c.queryParams" [class.selected]="$index === selected()">
        <span class="circle"><mat-icon>{{ c.icon }}</mat-icon></span>
        <strong>{{ c.text | t }}</strong>
        <span class="about">{{ c.description | t }}</span>
        <span class="go"><mat-icon class="pk-flip">chevron_right</mat-icon></span>
      </a>
    }
  `,
  styles: `
    :host { display: grid; grid-template-columns: repeat(auto-fill, minmax(170px, 1fr)); gap: 32px 20px; padding-bottom: 18px; }
    a { position: relative; display: flex; flex-direction: column; align-items: center; gap: 8px; min-height: 190px; padding: 28px 16px 36px; border: 1px solid var(--pk-gold-line); border-radius: 12px; background: var(--pk-surface); color: var(--pk-text); text-align: center; text-decoration: none; box-shadow: 0 6px 16px rgb(28 28 30 / 10%); }
    .circle { display: grid; place-items: center; width: 72px; height: 72px; margin-bottom: 8px; border-radius: 50%; border: 1px solid var(--pk-gold); background: linear-gradient(160deg, var(--pk-brand-light), var(--pk-brand-dark)); color: var(--pk-gold-line); }
    .circle mat-icon { font-size: 36px; width: 36px; height: 36px; }
    strong { font-size: 1.0625rem; font-weight: 600; }
    .about { font-size: 0.8125rem; line-height: 1.4; }
    .go { position: absolute; bottom: -17px; display: grid; place-items: center; width: 34px; height: 34px; border-radius: 50%; background: var(--pk-gold); color: #fff; }
    .selected, a:hover, a:focus-visible { background: linear-gradient(170deg, var(--pk-brand-light), var(--pk-brand-dark)); color: var(--pk-on-brand); }
    a:focus-visible { outline: 2px solid var(--pk-gold); outline-offset: 3px; }
  `,
})
export class CategoryCards {
  readonly items = input.required<Category[]>();
  /** Index of the card shown as chosen. */
  readonly selected = input<number>();
}
