import { HttpClient, HttpContext } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Observable } from 'rxjs';
import { HANDLE_ERROR_LOCALLY } from './http';
import { LanguageService, TranslatePipe } from './language';
import { StatusChip, StatusTone } from './status-chip';

type HealthStatus = 'Unknown' | 'Up' | 'Degraded' | 'Down';

interface HealthView {
  overall: HealthStatus;
  intervalSeconds: number;
  services: {
    name: string;
    status: HealthStatus;
    since: string | null;
    checkedAt: string | null;
    responseMs: number | null;
    detail: string | null;
    version: string | null;
    startedAt: string | null;
    components: { name: string; status: HealthStatus; detail: string | null }[];
    uptime24h: number | null;
    uptime30d: number | null;
  }[];
  events: { at: string; service: string; status: HealthStatus; detail: string | null }[];
}

const URL = '/platform/monitor/api/status';
const TONES: Record<HealthStatus, StatusTone> = { Unknown: 'neutral', Up: 'good', Degraded: 'wait', Down: 'bad' };
const ICONS: Record<HealthStatus, string> = { Unknown: 'hourglass_empty', Up: 'check_circle', Degraded: 'warning', Down: 'error' };
const ORDER: HealthStatus[] = ['Down', 'Degraded', 'Unknown', 'Up'];

/** Live status of every service the monitor watches, problems first. Needs the role Platform.Operator or Platform.Admin. */
@Component({
  selector: 'pk-service-health',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatButton, MatIcon, StatusChip, TranslatePipe],
  template: `
    @if (failed()) {
      <p class="banner bad" role="alert"><mat-icon>cloud_off</mat-icon><strong>{{ 'kit.health.unavailable' | t }}</strong>
        <button matButton="outlined" [disabled]="busy()" (click)="checkNow()">{{ 'kit.health.checkNow' | t }}</button></p>
    } @else if (view(); as v) {
      <div class="banner" [class]="tones[v.overall]" role="status">
        <mat-icon>{{ icons[v.overall] }}</mat-icon>
        <strong>{{ 'kit.health.all.' + v.overall | t }}</strong>
        @if (checked(); as at) { <span>{{ 'kit.health.checked' | t: { time: at } }}</span> }
        <button matButton="outlined" [disabled]="busy()" (click)="checkNow()">{{ 'kit.health.checkNow' | t }}</button>
      </div>
      <ul class="cards">
        @for (s of services(); track s.name) {
          <li [class]="'pk-card ' + tones[s.status]">
            <div class="head"><h2>{{ s.name }}</h2><pk-status [tone]="tones[s.status]" [label]="'kit.health.' + s.status | t" /></div>
            @if (s.since) { <p class="pk-muted">{{ 'kit.health.since' | t: { time: language.date(s.since, true) } }}</p> }
            @if (s.detail && !s.components.length) { <p class="reason" dir="auto">{{ s.detail }}</p> }
            @if (s.components.length) {
              <ul class="parts">
                @for (c of s.components; track c.name) {
                  <li>
                    <mat-icon [class]="tones[c.status]" [attr.aria-label]="'kit.health.' + c.status | t" aria-hidden="false">{{ icons[c.status] }}</mat-icon>
                    <span>{{ partName(c.name) }}@if (c.detail && c.status !== 'Up') { <span class="reason" dir="auto">{{ c.detail }}</span> }</span>
                  </li>
                }
              </ul>
            }
            <dl>
              @if (s.responseMs !== null) { <div><dt>{{ 'kit.health.response' | t }}</dt><dd dir="ltr">{{ language.number(s.responseMs) }} ms</dd></div> }
              @if (s.uptime24h !== null) { <div><dt>{{ 'kit.health.uptime24h' | t }}</dt><dd dir="ltr">{{ s.uptime24h }}%</dd></div> }
              @if (s.uptime30d !== null) { <div><dt>{{ 'kit.health.uptime30d' | t }}</dt><dd dir="ltr">{{ s.uptime30d }}%</dd></div> }
              @if (s.version) { <div><dt>{{ 'kit.health.version' | t }}</dt><dd dir="ltr">{{ s.version.split('+')[0] }}</dd></div> }
              @if (s.startedAt) { <div><dt>{{ 'kit.health.started' | t }}</dt><dd>{{ language.date(s.startedAt, true) }}</dd></div> }
            </dl>
          </li>
        }
      </ul>
      <section class="pk-card">
        <h2>{{ 'kit.health.history' | t }}</h2>
        <ul class="events">
          @for (e of v.events; track $index) {
            <li>
              <time [attr.datetime]="e.at">{{ language.date(e.at, true) }}</time><span>{{ e.service }}</span>
              <pk-status [tone]="tones[e.status]" [label]="'kit.health.' + e.status | t" /><span class="pk-muted" dir="auto">{{ e.detail }}</span>
            </li>
          } @empty { <li class="pk-muted">{{ 'kit.health.noHistory' | t }}</li> }
        </ul>
      </section>
    }
  `,
  styles: `
    :host { display: grid; gap: 20px; }
    ul { list-style: none; margin: 0; padding: 0; }
    p { margin: 0; }
    h2 { margin: 0; font-size: 1rem; overflow-wrap: anywhere; }
    .banner { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 12px; padding: 12px 16px; border: 1px solid var(--pk-border); border-radius: 8px; background: var(--pk-surface); }
    .banner button { margin-inline-start: auto; background: var(--pk-surface); }
    .banner.good { background: var(--pk-good-bg); border-color: var(--pk-good-line); }
    .banner.wait { background: var(--pk-wait-bg); }
    .banner.bad { background: var(--pk-bad-bg); border-color: var(--pk-bad-line); }
    .good > mat-icon, mat-icon.good { color: var(--pk-good); }
    .wait > mat-icon, mat-icon.wait { color: var(--pk-wait); }
    .bad > mat-icon, mat-icon.bad { color: var(--pk-bad); }
    .cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(290px, 100%), 1fr)); gap: 16px; align-items: start; }
    .cards > li { display: grid; gap: 12px; border-block-start: 3px solid var(--pk-border); font-size: 0.875rem; }
    .cards > .good { border-block-start-color: var(--pk-good); }
    .cards > .wait { border-block-start-color: var(--pk-wait); }
    .cards > .bad { border-block-start-color: var(--pk-bad); }
    .head { display: flex; align-items: start; justify-content: space-between; gap: 8px; }
    .parts { display: grid; gap: 6px; }
    .parts li { display: flex; gap: 8px; }
    .parts mat-icon { flex: none; width: 18px; height: 18px; font-size: 18px; }
    .reason { display: block; color: var(--pk-text-muted); overflow-wrap: anywhere; }
    dl { display: grid; gap: 4px; margin: 0; padding-block-start: 12px; border-block-start: 1px solid var(--pk-border); }
    dl div { display: flex; justify-content: space-between; gap: 12px; }
    dt { color: var(--pk-text-muted); }
    dd { margin: 0; font-variant-numeric: tabular-nums; }
    .events { font-size: 0.875rem; margin-block-start: 8px; }
    .events li { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 16px; padding: 8px 0; border-block-start: 1px solid var(--pk-border); }
    .events time { min-width: 150px; color: var(--pk-text-muted); }
  `,
})
export class ServiceHealth {
  protected readonly language = inject(LanguageService);
  private readonly http = inject(HttpClient);
  private readonly quiet = { context: new HttpContext().set(HANDLE_ERROR_LOCALLY, true) };
  protected readonly tones = TONES;
  protected readonly icons = ICONS;
  protected readonly view = signal<HealthView | undefined>(undefined);
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);
  protected readonly services = computed(() =>
    [...(this.view()?.services ?? [])].sort((a, b) => ORDER.indexOf(a.status) - ORDER.indexOf(b.status)),
  );

  /** Oldest of the last checks, so one stuck check cannot hide behind the others. */
  protected readonly checked = computed(() => {
    const times = this.services().map((s) => s.checkedAt).filter((t) => t !== null);
    return times.length ? new Date(Math.min(...times.map((t) => Date.parse(t)))).toLocaleTimeString(this.language.locale()) : null;
  });

  constructor() {
    this.load(this.http.get<HealthView>(URL, this.quiet));
    const timer = setInterval(() => {
      if (document.visibilityState === 'visible' && !this.busy()) this.load(this.http.get<HealthView>(URL, this.quiet));
    }, 10_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected checkNow(): void {
    this.load(this.http.post<HealthView>(`${URL}/check`, null, this.quiet));
  }

  protected partName(name: string): string {
    const key = `kit.health.part.${name}`;
    return this.language.has(key) ? this.language.t(key) : name;
  }

  private load(request: Observable<HealthView>): void {
    this.busy.set(true);
    request.subscribe({
      next: (v) => {
        this.view.set(v);
        this.failed.set(false);
        this.busy.set(false);
      },
      // An old "all is well" must not stay on screen when the monitor stops answering.
      error: () => {
        this.failed.set(true);
        this.busy.set(false);
      },
    });
  }
}
