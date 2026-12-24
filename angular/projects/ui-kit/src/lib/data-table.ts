import { CdkConnectedOverlay, CdkOverlayOrigin, ConnectedPosition } from '@angular/cdk/overlay';
import { HttpClient, HttpContext, HttpParams } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, effect, inject, input, linkedSignal, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatFormField } from '@angular/material/form-field';
import { MatIcon } from '@angular/material/icon';
import { MatMenu, MatMenuItem, MatMenuTrigger } from '@angular/material/menu';
import { MatProgressBar } from '@angular/material/progress-bar';
import { MatOption, MatSelect } from '@angular/material/select';
import { MatSlideToggle } from '@angular/material/slide-toggle';
import { MatSort, MatSortHeader, Sort } from '@angular/material/sort';
import { MatTableModule } from '@angular/material/table';
import { RouterLink } from '@angular/router';
import { Subject, catchError, debounceTime, of, switchMap } from 'rxjs';
import { downloadFile, localPath } from './download';
import { ErrorMessages, HANDLE_ERROR_LOCALLY } from './http';
import { LanguageService, TranslatePipe } from './language';
import { PagedResult } from './models';
import { StatusChip, StatusTone } from './status-chip';

export interface TableColumn<T> {
  key: string;
  /** Text key for the heading. */
  text: string;
  sortable?: boolean;
  /** Aligns to the end and keeps digits in line. */
  numeric?: boolean;
  /** Long text: wraps and stops after two lines. */
  long?: boolean;
  value: (row: T, language: LanguageService) => string;
  tone?: (row: T) => StatusTone;
  /** Makes the cell a link: a path in this portal, or a full address elsewhere. */
  link?: (row: T) => string;
}

export interface TableFilter {
  key: string;
  text: string;
  options: { value: string; text: string }[];
}

/** Extra field behind the Advanced Search switch. */
export interface AdvancedField {
  key: string;
  text: string;
  type: 'text' | 'number';
}

export interface RowAction<T> {
  /** Text key. */
  text: string;
  icon: string;
  /** approve is green, reject is red, menu goes under the "..." button. */
  kind?: 'approve' | 'reject' | 'menu';
  show?: (row: T) => boolean;
  run: (row: T) => void;
}

const BELOW: ConnectedPosition[] = [
  { originX: 'start', originY: 'bottom', overlayX: 'start', overlayY: 'top' },
  { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top' },
];
const PAGE_SIZES = [15, 25, 50, 100];

/**
 * Server-side table. The API receives page, pageSize, search, sort, desc, from, to and your filter keys, and returns PagedResult.
 * "from" and "to" are the start of the first day and the end of the last day, in the user's time zone.
 */
@Component({
  selector: 'pk-data-table',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    CdkConnectedOverlay, CdkOverlayOrigin, MatButton, MatFormField, MatIcon, MatIconButton, MatMenu, MatMenuItem, MatMenuTrigger, MatOption,
    MatProgressBar, MatSelect, MatSlideToggle, MatSort, MatSortHeader, MatTableModule, RouterLink, StatusChip, TranslatePipe,
  ],
  template: `
    <div class="tools main">
      @if (searchable()) {
        <label class="box search">
          <input type="search" maxlength="100" [value]="search()" (input)="typed.next($any($event.target).value)" [placeholder]="searchText() | t" [attr.aria-label]="searchText() | t" />
          <mat-icon>search</mat-icon>
        </label>
      }
      @for (f of filters(); track f.key) {
        <mat-form-field appearance="outline" subscriptSizing="dynamic">
          <mat-select [placeholder]="f.text | t" [attr.aria-label]="f.text | t" [value]="chosen()[f.key] ?? null" (valueChange)="choose(f.key, $event)">
            <mat-option [value]="null">{{ 'kit.all' | t }}</mat-option>
            @for (o of f.options; track o.value) { <mat-option [value]="o.value">{{ o.text | t }}</mat-option> }
          </mat-select>
        </mat-form-field>
      }
      @if (dateRange()) {
        <button type="button" class="box dates" cdkOverlayOrigin #origin="cdkOverlayOrigin" [attr.aria-expanded]="datesOpen()" (click)="datesOpen.set(!datesOpen())">
          <span>{{ datesLabel() }}</span><mat-icon>arrow_drop_down</mat-icon>
        </button>
        <ng-template cdkConnectedOverlay [cdkConnectedOverlayOrigin]="origin" [cdkConnectedOverlayOpen]="datesOpen()" [cdkConnectedOverlayPositions]="below" cdkConnectedOverlayHasBackdrop
          cdkConnectedOverlayBackdropClass="cdk-overlay-transparent-backdrop" (backdropClick)="datesOpen.set(false)" (detach)="datesOpen.set(false)">
          <div class="popup">
            <label>{{ 'kit.from' | t }}<input class="box" type="date" [value]="from()" [max]="to()" (change)="setDates($any($event.target).value, to())" /></label>
            <label>{{ 'kit.to' | t }}<input class="box" type="date" [value]="to()" [min]="from()" (change)="setDates(from(), $any($event.target).value)" /></label>
            <button matButton (click)="setDates('', ''); datesOpen.set(false)">{{ 'kit.clear' | t }}</button>
          </div>
        </ng-template>
      }
      @if (advanced().length) {
        <mat-slide-toggle labelPosition="before" hideIcon [checked]="advancedOpen()" (change)="toggleAdvanced($event.checked)">{{ 'kit.advancedSearch' | t }}</mat-slide-toggle>
      }
      @if (exportUrl()) {
        <button matButton="outlined" class="export" [disabled]="result().total === 0" (click)="export()"><mat-icon>file_upload</mat-icon>{{ 'kit.export' | t }}</button>
      }
    </div>
    @if (advancedOpen() && advanced().length) {
      <div class="tools advanced">
        @for (a of advanced(); track a.key) {
          <label>{{ a.text | t }}<input class="box" [type]="a.type" step="any" maxlength="100" [value]="chosen()[a.key] ?? ''" (change)="choose(a.key, $any($event.target).value)" /></label>
        }
      </div>
    }
    <div class="progress">@if (loading()) { <mat-progress-bar mode="indeterminate" /> }</div>
    @if (error(); as message) {
      <div class="empty" role="alert"><p>{{ message }}</p><button matButton="outlined" (click)="reload()">{{ 'kit.retry' | t }}</button></div>
    } @else {
      <div class="scroll">
        <table mat-table [dataSource]="result().items" matSort (matSortChange)="sortBy($event)">
          @for (c of columns(); track c.key) {
            <ng-container [matColumnDef]="c.key">
              <th mat-header-cell *matHeaderCellDef [mat-sort-header]="c.key" [disabled]="!c.sortable" [arrowPosition]="c.numeric ? 'before' : 'after'" [class.numeric]="c.numeric">{{ c.text | t }}</th>
              <td mat-cell *matCellDef="let row" [class.numeric]="c.numeric" [class.long]="c.long">
                @if (c.tone) { <pk-status [tone]="c.tone(row)" [label]="c.value(row, language)" /> }
                @else if (c.link) {
                  @if (localPath(c.link(row)); as path) { <a [routerLink]="path">{{ c.value(row, language) }}</a> }
                  @else { <a [href]="c.link(row)">{{ c.value(row, language) }}</a> }
                }
                @else if (c.long) { <span class="clamp" dir="auto" [title]="c.value(row, language)">{{ c.value(row, language) }}</span> }
                @else { <bdi>{{ c.value(row, language) }}</bdi> }
              </td>
            </ng-container>
          }
          <ng-container matColumnDef="pk-actions" stickyEnd>
            <th mat-header-cell *matHeaderCellDef>{{ 'kit.actions' | t }}</th>
            <td mat-cell *matCellDef="let row">
              <div class="row-actions">
                @for (a of buttonsFor(row); track $index) {
                  <button matButton="outlined" [class]="a.kind ?? 'plain'" (click)="a.run(row)"><mat-icon>{{ a.icon }}</mat-icon>{{ a.text | t }}</button>
                }
                @if (menuFor(row); as more) {
                  @if (more.length) {
                    <button matIconButton class="more" [matMenuTriggerFor]="menu" [attr.aria-label]="'kit.more' | t"><mat-icon>more_horiz</mat-icon></button>
                    <mat-menu #menu="matMenu">
                      @for (a of more; track $index) { <button mat-menu-item (click)="a.run(row)"><mat-icon>{{ a.icon }}</mat-icon>{{ a.text | t }}</button> }
                    </mat-menu>
                  }
                }
              </div>
            </td>
          </ng-container>
          <tr mat-header-row *matHeaderRowDef="keys()"></tr>
          <tr mat-row *matRowDef="let row; columns: keys()"></tr>
        </table>
      </div>
      @if (result().total === 0 && !loading()) { <p class="empty">{{ (filtered() ? 'kit.noMatches' : 'kit.empty') | t }}</p> }
      <div class="pager">
        <button matIconButton [disabled]="page() <= 1" (click)="page.set(page() - 1)" [attr.aria-label]="'kit.previousPage' | t"><mat-icon class="pk-flip">chevron_left</mat-icon></button>
        <span aria-live="polite">{{ 'kit.pageOf' | t: { page: page(), pages: pages(), total: language.number(result().total) } }}</span>
        <button matIconButton [disabled]="page() >= pages()" (click)="page.set(page() + 1)" [attr.aria-label]="'kit.nextPage' | t"><mat-icon class="pk-flip">chevron_right</mat-icon></button>
        <span class="space"></span>
        <span id="pk-rows">{{ 'kit.rowsPerPage' | t }}</span>
        <mat-form-field appearance="outline" subscriptSizing="dynamic" class="size">
          <mat-select aria-labelledby="pk-rows" [value]="pageSize()" (valueChange)="pageSize.set($event); page.set(1)">
            @for (s of sizes; track s) { <mat-option [value]="s">{{ s }}</mat-option> }
          </mat-select>
        </mat-form-field>
      </div>
    }
  `,
  styles: `
    :host {
      --mat-form-field-container-height: 38px; --mat-form-field-container-vertical-padding: 7px; --mat-select-trigger-text-size: 0.875rem;
      --mat-form-field-container-text-size: 0.875rem; --mat-button-outlined-container-height: 38px; --mat-button-outlined-horizontal-padding: 14px; --mat-button-outlined-label-text-color: var(--pk-text);
      --mat-table-header-container-height: 44px; --mat-table-row-item-container-height: 54px; --mat-table-header-headline-weight: 600;
      --mat-table-row-item-label-text-size: 0.8125rem; --mat-table-header-headline-size: 0.8125rem; font-size: 0.8125rem;
      --mat-table-row-item-outline-color: var(--pk-border); --mat-table-background-color: var(--pk-surface);
    }
    .tools { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; margin-bottom: 8px; }
    .tools:not(:has(> *)) { display: none; }
    .tools mat-form-field { width: 124px; }
    mat-slide-toggle { --mat-slide-toggle-label-text-size: 0.8125rem; }
    .box { box-sizing: border-box; height: 38px; padding: 0 10px; border: 1px solid var(--pk-control-border); border-radius: var(--pk-radius); background: var(--pk-surface); color: var(--pk-text); font: inherit; font-size: 0.875rem; }
    .box:focus-visible, .box:focus-within { outline: 2px solid var(--pk-brand); outline-offset: -1px; }
    .search { display: flex; align-items: center; flex: 0 1 200px; min-width: 0; }
    .search input { flex: 1; width: 0; min-width: 0; border: 0; outline: 0; background: none; font: inherit; color: inherit; }
    .search mat-icon { font-size: 20px; width: 20px; height: 20px; color: var(--pk-text-muted); }
    .dates { display: flex; align-items: center; gap: 4px; cursor: pointer; }
    .popup { display: flex; flex-wrap: wrap; align-items: end; gap: 12px; margin-top: 4px; padding: 16px; border: 1px solid var(--pk-border); border-radius: 8px; background: var(--pk-surface); box-shadow: 0 8px 24px rgb(28 28 30 / 16%); }
    .popup label, .advanced label { display: grid; gap: 4px; font-size: 0.8125rem; color: var(--pk-text-muted); }
    .advanced { padding: 12px; border-radius: var(--pk-radius); background: var(--pk-table-head); }
    .export { margin-inline-start: auto; }
    .progress { height: 4px; }
    .scroll { overflow-x: auto; border: 1px solid var(--pk-border); border-radius: var(--pk-radius); }
    table { width: 100%; background: transparent; }
    th.mat-mdc-header-cell { background: var(--pk-table-head); }
    td.mat-mdc-table-sticky { background: var(--pk-surface); }
    .mat-mdc-table-sticky { border-inline-start: 1px solid var(--pk-border); }
    th, td { white-space: nowrap; padding-inline: 9px; }
    tr:last-child td { border-bottom: 0; }
    .numeric { text-align: end; font-variant-numeric: tabular-nums; }
    .long { white-space: normal; min-width: 130px; max-width: 320px; }
    .clamp { display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 2; overflow: hidden; overflow-wrap: anywhere; }
    a { color: var(--pk-brand); font-weight: 500; }
    .row-actions { display: flex; align-items: center; gap: 6px; --mat-button-outlined-container-height: 30px; --mat-button-outlined-horizontal-padding: 10px; --mat-button-outlined-label-text-size: 0.75rem; --mat-button-outlined-icon-spacing: 4px; }
    .approve { --mat-button-outlined-label-text-color: var(--pk-good); --mat-button-outlined-outline-color: var(--pk-good-line); background: var(--pk-good-bg); }
    .reject { --mat-button-outlined-label-text-color: var(--pk-bad); --mat-button-outlined-outline-color: var(--pk-bad-line); background: var(--pk-bad-bg); }
    .more, .pager button { --mat-icon-button-container-shape: var(--pk-radius); --mat-icon-button-state-layer-size: 30px; --mat-icon-button-icon-size: 18px; width: 30px; height: 30px; padding: 5px; border: 1px solid var(--pk-control-border); }
    .more mat-icon, .pager button mat-icon { font-size: 18px; width: 18px; height: 18px; line-height: 18px; }
    .empty { text-align: center; padding: 32px 16px; margin: 0; color: var(--pk-text-muted); }
    .pager { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; padding-top: 14px; }
    .size { width: 80px; }
    .space { flex: 1; }
  `,
})
export class DataTable<T> {
  readonly url = input.required<string>();
  readonly columns = input.required<TableColumn<T>[]>();
  readonly filters = input<TableFilter[]>([]);
  readonly advanced = input<AdvancedField[]>([]);
  readonly actions = input<RowAction<T>[]>([]);
  readonly searchable = input(true);
  readonly searchText = input('kit.search');
  readonly dateRange = input(false);
  /** Offers an Excel download with the same filters. */
  readonly exportUrl = input<string>();
  /** Starting values by filter key, plus "search" and "advanced", for example from the page address. */
  readonly initial = input<Record<string, string | undefined>>({});

  protected readonly below = BELOW;
  protected readonly sizes = PAGE_SIZES;
  protected readonly localPath = localPath;
  protected readonly language = inject(LanguageService);
  private readonly http = inject(HttpClient);
  private readonly messages = inject(ErrorMessages);

  protected readonly page = linkedSignal(() => (this.initial(), 1));
  protected readonly pageSize = signal(PAGE_SIZES[0]);
  protected readonly search = linkedSignal(() => this.initial()['search'] ?? '');
  protected readonly advancedOpen = linkedSignal(() => !!this.initial()['advanced']);
  protected readonly chosen = linkedSignal<Record<string, string | undefined>>(() => ({ ...this.initial(), search: undefined, advanced: undefined }));
  protected readonly from = signal('');
  protected readonly to = signal('');
  protected readonly datesOpen = signal(false);
  private readonly sort = signal<Sort>({ active: '', direction: '' });
  private readonly version = signal(0);

  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly result = signal<PagedResult<T>>({ items: [], total: 0, page: 1, pageSize: PAGE_SIZES[0] });
  protected readonly pages = computed(() => Math.max(1, Math.ceil(this.result().total / this.pageSize())));
  protected readonly keys = computed(() => [...this.columns().map((c) => c.key), ...(this.actions().length ? ['pk-actions'] : [])]);
  protected readonly filtered = computed(() => !!this.search() || !!this.from() || !!this.to() || Object.values(this.chosen()).some(Boolean));
  protected readonly datesLabel = computed(() => {
    if (!this.from() && !this.to()) return this.language.t('kit.dateRange');
    const show = (day: string) => (day ? this.language.date(startOf(day)) : '…');
    return `${show(this.from())} – ${show(this.to())}`;
  });
  protected readonly typed = new Subject<string>();

  constructor() {
    const requests = new Subject<{ url: string; params: HttpParams }>();
    // switchMap drops the answer to an older request, so fast typing never shows stale rows.
    requests
      .pipe(
        switchMap(({ url, params }) =>
          this.http.get<PagedResult<T>>(url, { params, context: new HttpContext().set(HANDLE_ERROR_LOCALLY, true) }).pipe(
            catchError((e: unknown) => {
              this.error.set(this.messages.describe(e));
              return of(null);
            }),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((r) => {
        if (r) this.result.set(r);
        this.loading.set(false);
        // The last row of the last page may just have been approved away.
        if (r && this.page() > this.pages()) this.page.set(this.pages());
      });
    this.typed.pipe(debounceTime(300), takeUntilDestroyed()).subscribe((text) => {
      this.search.set(text.trim());
      this.page.set(1);
    });
    effect(() => {
      this.version();
      const params = this.query().set('page', this.page()).set('pageSize', this.pageSize());
      const url = this.url();
      untracked(() => {
        this.loading.set(true);
        this.error.set(null);
        requests.next({ url, params });
      });
    });
  }

  /** Call after changing data elsewhere. */
  reload(): void {
    this.version.update((v) => v + 1);
  }

  protected buttonsFor(row: T): RowAction<T>[] {
    return this.actions().filter((a) => a.kind !== 'menu' && (a.show?.(row) ?? true));
  }

  protected menuFor(row: T): RowAction<T>[] {
    return this.actions().filter((a) => a.kind === 'menu' && (a.show?.(row) ?? true));
  }

  protected choose(key: string, value: string | null): void {
    this.chosen.update((c) => ({ ...c, [key]: value ?? undefined }));
    this.page.set(1);
  }

  protected toggleAdvanced(open: boolean): void {
    this.advancedOpen.set(open);
    // Closing clears the fields, so hidden values never filter the list.
    if (!open) for (const a of this.advanced()) this.choose(a.key, null);
  }

  protected setDates(from: string, to: string): void {
    this.from.set(from);
    this.to.set(to);
    this.page.set(1);
  }

  protected sortBy(sort: Sort): void {
    this.sort.set(sort);
    this.page.set(1);
  }

  protected export(): void {
    downloadFile(this.http, this.exportUrl()!, this.query().set('lang', this.language.lang()));
  }

  private query(): HttpParams {
    let params = new HttpParams();
    if (this.search()) params = params.set('search', this.search());
    if (this.from()) params = params.set('from', startOf(this.from()));
    if (this.to()) params = params.set('to', startOf(this.to(), 1));
    for (const [key, value] of Object.entries(this.chosen())) if (value) params = params.set(key, value);
    const { active, direction } = this.sort();
    if (direction) params = params.set('sort', active).set('desc', direction === 'desc');
    return params;
  }
}

/** Midnight at the start of a yyyy-mm-dd day in the user's time zone, optionally some days later. */
function startOf(day: string, addDays = 0): string {
  const [y, m, d] = day.split('-').map(Number);
  return new Date(y, m - 1, d + addDays).toISOString();
}
