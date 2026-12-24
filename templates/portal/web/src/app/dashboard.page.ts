import { httpResource } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { BarItem, BarList, LanguageService, StatTile, TranslatePipe } from '@platform/ui-kit';
import { API, RequestStatus, Summary } from './requests/models';

@Component({
  selector: 'app-dashboard',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [BarList, StatTile, TranslatePipe],
  template: `
    <div class="pk-page">
      <h1>{{ 'nav.dashboard' | t }}</h1>
      @if (summary.hasValue()) {
        <div class="stats">
          @for (s of stats(); track s.label) { <pk-stat [label]="s.label" [value]="s.value" [note]="s.note" /> }
        </div>
        <section class="pk-card">
          <h2>{{ 'dashboard.byDepartment' | t }}</h2>
          @if (bars().length) { <pk-bars [items]="bars()" /> } @else { <p class="pk-muted">{{ 'kit.empty' | t }}</p> }
        </section>
      }
    </div>
  `,
  styles: `.stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 16px; }`,
})
export class DashboardPage {
  private readonly language = inject(LanguageService);
  protected readonly summary = httpResource<Summary>(() => `${API}/summary`);

  protected readonly stats = computed(() => {
    const rows = this.summary.value()!.byStatus;
    const tile = (key: string, statuses?: RequestStatus[]) => {
      const mine = rows.filter((r) => !statuses || statuses.includes(r.status));
      return {
        label: this.language.t(key),
        value: this.money(mine.reduce((sum, r) => sum + r.amount, 0)),
        note: this.language.t('dashboard.requests', { count: mine.reduce((sum, r) => sum + r.count, 0) }),
      };
    };
    return [tile('dashboard.total'), tile('dashboard.waiting', ['InApproval']), tile('dashboard.approved', ['Approved'])];
  });

  protected readonly bars = computed<BarItem[]>(() =>
    this.summary.value()!.byDepartment.map((d) => ({ label: this.language.t(`department.${d.department}`), value: d.amount, text: this.money(d.amount) })),
  );

  private money(value: number): string {
    return this.language.number(value, { maximumFractionDigits: 0 });
  }
}
