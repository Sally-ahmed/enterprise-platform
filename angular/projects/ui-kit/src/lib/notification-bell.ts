import { HttpClient, HttpContext } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { MatBadge } from '@angular/material/badge';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatMenu, MatMenuTrigger } from '@angular/material/menu';
import { Router } from '@angular/router';
import { localPath } from './download';
import { HANDLE_ERROR_LOCALLY } from './http';
import { LanguageService, TranslatePipe } from './language';
import { PagedResult } from './models';

interface NotificationItem {
  id: string;
  titleEn: string;
  titleAr: string;
  bodyEn: string;
  bodyAr: string;
  link: string | null;
  createdAt: string;
  read: boolean;
}

const URL = '/platform/notifications/api/notifications/mine';
const REFRESH_MS = 30_000;

@Component({
  selector: 'pk-notification-bell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatBadge, MatButton, MatIconButton, MatIcon, MatMenu, MatMenuTrigger, TranslatePipe],
  template: `
    <button matIconButton [matMenuTriggerFor]="menu" (menuOpened)="load()" [attr.aria-label]="'kit.notifications.count' | t: { count: unread() }">
      <mat-icon [matBadge]="unread()" [matBadgeHidden]="unread() === 0" matBadgeColor="warn" aria-hidden="false">notifications</mat-icon>
    </button>
    <mat-menu #menu="matMenu" class="pk-bell-menu">
      <div class="head">
        <strong>{{ 'kit.notifications' | t }}</strong>
        @if (unread() > 0) {
          <button matButton (click)="markRead(); $event.stopPropagation()">{{ 'kit.markRead' | t }}</button>
        }
      </div>
      @for (n of items(); track n.id) {
        <button type="button" class="item" [class.unread]="!n.read" (click)="open(n)">
          <span class="title">{{ language.pick({ en: n.titleEn, ar: n.titleAr }) }}</span>
          <span>{{ language.pick({ en: n.bodyEn, ar: n.bodyAr }) }}</span>
          <span class="time">{{ language.date(n.createdAt, true) }}</span>
        </button>
      } @empty {
        <p class="none">{{ 'kit.notifications.none' | t }}</p>
      }
    </mat-menu>
  `,
  styles: `
    .head { display: flex; align-items: center; justify-content: space-between; padding: 4px 16px 8px; min-height: 40px; }
    .item { display: grid; gap: 2px; width: 100%; padding: 10px 16px; border: 0; border-top: 1px solid var(--pk-border); background: none; font: inherit; font-size: 0.875rem; color: inherit; text-align: start; cursor: pointer; }
    .item:hover, .item:focus-visible { background: var(--pk-neutral-bg); }
    .title { font-weight: 400; }
    .unread .title { font-weight: 700; }
    .time { color: var(--pk-text-muted); font-size: 0.75rem; }
    .none { padding: 8px 16px; margin: 0; color: var(--pk-text-muted); }
  `,
})
export class NotificationBell {
  protected readonly language = inject(LanguageService);
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  // A failed background refresh should not interrupt the user.
  private readonly quiet = { context: new HttpContext().set(HANDLE_ERROR_LOCALLY, true) };

  protected readonly unread = signal(0);
  protected readonly items = signal<NotificationItem[]>([]);

  constructor() {
    this.refresh();
    const timer = setInterval(() => document.visibilityState === 'visible' && this.refresh(), REFRESH_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected load(): void {
    this.http.get<PagedResult<NotificationItem>>(URL).subscribe((r) => this.items.set(r.items));
    this.refresh();
  }

  protected open(n: NotificationItem): void {
    if (!n.read) this.markRead([n]);
    if (!n.link) return;
    const path = localPath(n.link);
    if (path) void this.router.navigateByUrl(path);
    else globalThis.open(n.link, '_blank', 'noopener');
  }

  protected markRead(items = this.items().filter((n) => !n.read)): void {
    this.http.post(`${URL}/read`, items.map((n) => n.id)).subscribe(() => this.load());
  }

  private refresh(): void {
    this.http.get<{ count: number }>(`${URL}/unread-count`, this.quiet).subscribe({
      next: (r) => this.unread.set(r.count),
      error: () => undefined,
    });
  }
}
