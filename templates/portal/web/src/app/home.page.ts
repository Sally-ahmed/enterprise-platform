import { ChangeDetectionStrategy, Component } from '@angular/core';
import { Category, CategoryCards, TranslatePipe } from '@platform/ui-kit';
import { DEPARTMENTS } from './requests/models';

const ICONS: Record<string, string> = { IT: 'devices', HR: 'groups', Finance: 'account_balance', Operations: 'local_shipping' };

@Component({
  selector: 'app-home',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CategoryCards, TranslatePipe],
  template: `
    <div class="pk-page">
      <div><h1>{{ 'home.title' | t }}</h1><p class="hint">{{ 'home.hint' | t }}</p></div>
      <pk-category-cards [items]="categories" [selected]="0" />
    </div>
  `,
  styles: `.hint { margin: 6px 0 0; }`,
})
export class HomePage {
  protected readonly categories: Category[] = DEPARTMENTS.map((department) => ({
    text: `department.${department}`, description: `home.${department}`, icon: ICONS[department], link: '/requests', queryParams: { department },
  }));
}
