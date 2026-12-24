import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Router, RouterLink } from '@angular/router';
import { AdvancedField, AuthService, DataTable, RowAction, TableColumn, TableFilter, TranslatePipe } from '@platform/ui-kit';
import { API, DEPARTMENT_OPTIONS, RequestRow, STATUSES, TONES } from './models';

@Component({
  selector: 'app-request-list',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DataTable, MatButton, MatIcon, RouterLink, TranslatePipe],
  template: `
    <div class="pk-page">
      <div class="pk-page-head">
        <h1>{{ 'nav.requests' | t }}</h1>
        <a matButton="filled" routerLink="/requests/new"><mat-icon>add</mat-icon>{{ 'request.new' | t }}</a>
      </div>
      <section class="pk-card">
        <pk-data-table [url]="api" [columns]="columns" [filters]="filters" [advanced]="advancedFields" [actions]="actions" [initial]="initial()"
          [dateRange]="true" searchText="request.search" [exportUrl]="api + '/export'" />
      </section>
    </div>
  `,
})
export class ListPage {
  // From the page address, so the home cards and the header search can open a filtered list.
  readonly search = input<string>();
  readonly department = input<string>();
  readonly advanced = input<string>();
  protected readonly initial = computed(() => ({ search: this.search(), department: this.department(), advanced: this.advanced() }));

  private readonly router = inject(Router);
  private readonly me = inject(AuthService).me()?.id;
  protected readonly api = API;

  protected readonly columns: TableColumn<RequestRow>[] = [
    { key: 'number', text: 'request.number', value: (r) => r.number },
    { key: 'requester', text: 'request.requester', value: (r) => r.requesterName },
    { key: 'department', text: 'request.department', sortable: true, value: (r, l) => l.t(`department.${r.department}`) },
    { key: 'title', text: 'request.details', sortable: true, long: true, value: (r) => `${r.title}. ${r.justification}` },
    { key: 'amount', text: 'request.amount', sortable: true, numeric: true, value: (r, l) => l.number(r.amount) },
    { key: 'createdAt', text: 'request.created', sortable: true, value: (r, l) => l.date(r.createdAt, true) },
    { key: 'status', text: 'request.status', value: (r, l) => l.t(`status.${r.status}`), tone: (r) => TONES[r.status] },
  ];

  protected readonly filters: TableFilter[] = [
    { key: 'department', text: 'request.department', options: DEPARTMENT_OPTIONS },
    { key: 'status', text: 'request.status', options: STATUSES.map((value) => ({ value, text: `status.${value}` })) },
  ];

  protected readonly advancedFields: AdvancedField[] = [
    { key: 'minAmount', text: 'request.minAmount', type: 'number' },
    { key: 'maxAmount', text: 'request.maxAmount', type: 'number' },
  ];

  protected readonly actions: RowAction<RequestRow>[] = [
    { text: 'kit.viewEdit', icon: 'edit', show: (r) => this.canEdit(r), run: (r) => this.open(r) },
    { text: 'kit.view', icon: 'visibility', show: (r) => !this.canEdit(r), run: (r) => this.open(r) },
    { text: 'request.change', icon: 'edit', kind: 'menu', show: (r) => this.canEdit(r), run: (r) => this.open(r, 'edit') },
  ];

  private canEdit(r: RequestRow): boolean {
    return r.requesterId === this.me && (r.status === 'Draft' || r.status === 'Returned');
  }

  private open(r: RequestRow, ...rest: string[]): void {
    void this.router.navigate(['/requests', r.id, ...rest]);
  }
}
