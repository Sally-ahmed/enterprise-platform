import { BreakpointObserver } from '@angular/cdk/layout';
import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatMenu, MatMenuItem, MatMenuTrigger } from '@angular/material/menu';
import { MatSidenav, MatSidenavContainer, MatSidenavContent } from '@angular/material/sidenav';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthService } from './auth';
import { LanguageService, TranslatePipe } from './language';
import { NotificationBell } from './notification-bell';
import { ShellLayout, ShellSettings } from './shell-settings';

export interface NavItem {
  text: string;
  icon: string;
  link: string;
  /** Shown to anyone holding one of these. Leave out to show to everyone. */
  roles?: string[];
  /** Gold counter beside the item, hidden at zero. Pass a signal. */
  badge?: () => number;
}

/** Page frame with menu, account, language and notifications, in the two brand layouts. */
@Component({
  selector: 'pk-shell',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    MatButton, MatIconButton, MatIcon, MatMenu, MatMenuItem, MatMenuTrigger, MatSidenav, MatSidenavContainer, MatSidenavContent,
    NgTemplateOutlet, NotificationBell, RouterLink, RouterLinkActive, RouterOutlet, TranslatePipe,
  ],
  template: `
    <ng-template #brand>
      <a class="brand" routerLink="/">
        @if (logoUrl(); as url) { <img [src]="url" [alt]="title() | t" /> } @else { {{ title() | t }} }
      </a>
    </ng-template>
    <ng-template #tools>
      @if (language.available().length > 1) {
        <button matButton (click)="language.use(language.lang() === 'ar' ? 'en' : 'ar')" [attr.lang]="language.lang() === 'ar' ? 'en' : 'ar'">{{ 'kit.switchLanguage' | t }}</button>
      }
      <pk-notification-bell />
    </ng-template>
    <mat-menu #users="matMenu">
      <p class="dev">{{ 'kit.switchUser' | t }}</p>
      @for (u of auth.devUsers(); track u.id) { <button mat-menu-item (click)="auth.switchDevUser(u.id)">{{ u.name }}</button> }
    </mat-menu>

    @if (side()) {
      <mat-sidenav-container class="body">
        <mat-sidenav class="grey" [mode]="narrow() ? 'over' : 'side'" [opened]="menuOpen()" (openedChange)="menuOpen.set($event)">
          <div class="side-head">
            <button matIconButton (click)="menuOpen.set(false)" [attr.aria-label]="'kit.menu' | t"><mat-icon>menu</mat-icon></button>
            <ng-container [ngTemplateOutlet]="brand" />
          </div>
          <div class="greeting">
            <strong>{{ 'kit.welcomeBack' | t: { name } }}</strong>
            @if (pending() !== undefined) { <span>{{ 'kit.pending' | t: { count: pending()! } }}</span> }
          </div>
          <ng-container [ngTemplateOutlet]="links" />
        </mat-sidenav>
        <mat-sidenav-content>
          <header class="white-bar">
            @if (!menuOpen()) { <button matIconButton (click)="menuOpen.set(true)" [attr.aria-label]="'kit.menu' | t"><mat-icon>menu</mat-icon></button> }
            <strong class="where">{{ current() | t }}</strong>
            @if (searchLink()) {
              <form class="search" role="search" (submit)="$event.preventDefault(); search(box.value)">
                <mat-icon>search</mat-icon>
                <input #box type="search" maxlength="100" [placeholder]="'kit.search' | t" [attr.aria-label]="'kit.search' | t" />
                <button matButton="filled" type="button" (click)="search(box.value, true)">{{ 'kit.advancedSearch' | t }}</button>
              </form>
            }
            <span class="space"></span>
            <ng-container [ngTemplateOutlet]="tools" />
            @if (auth.isDev()) {
              <button matButton class="person" [matMenuTriggerFor]="users"><span class="avatar" aria-hidden="true">{{ initial }}</span><span class="who">{{ name }}</span><mat-icon iconPositionEnd>expand_more</mat-icon></button>
            } @else {
              <span class="person"><span class="avatar" aria-hidden="true">{{ initial }}</span><span class="who">{{ name }}</span></span>
              <button matIconButton class="leave" (click)="auth.signOut()" [attr.aria-label]="'kit.signOut' | t"><mat-icon class="pk-flip">logout</mat-icon></button>
            }
          </header>
          <main><router-outlet /></main>
        </mat-sidenav-content>
      </mat-sidenav-container>
    } @else {
      <header class="brand-bar">
        @if (narrow()) { <button matIconButton (click)="menuOpen.set(!menuOpen())" [attr.aria-label]="'kit.menu' | t"><mat-icon>menu</mat-icon></button> }
        <ng-container [ngTemplateOutlet]="brand" />
        <span class="space"></span>
        <ng-container [ngTemplateOutlet]="tools" />
        @if (auth.isDev()) {
          <button matButton [matMenuTriggerFor]="users"><mat-icon class="only-narrow">person</mat-icon><span class="who">{{ 'kit.welcome' | t: { name } }}</span><mat-icon iconPositionEnd>expand_more</mat-icon></button>
        } @else {
          <span class="who">{{ 'kit.welcome' | t: { name } }}</span>
          <button matButton (click)="auth.signOut()"><mat-icon class="pk-flip">logout</mat-icon>{{ 'kit.signOut' | t }}</button>
        }
      </header>
      <mat-sidenav-container class="body">
        <mat-sidenav [mode]="narrow() ? 'over' : 'side'" [opened]="menuOpen()" (openedChange)="menuOpen.set($event)"><ng-container [ngTemplateOutlet]="links" /></mat-sidenav>
        <mat-sidenav-content><main><router-outlet /></main></mat-sidenav-content>
      </mat-sidenav-container>
    }

    <ng-template #links>
      <nav [attr.aria-label]="'kit.menu' | t">
        @for (item of visibleItems(); track item.link) {
          <a [routerLink]="item.link" routerLinkActive="active" ariaCurrentWhenActive="page" [routerLinkActiveOptions]="{ paths: 'subset', queryParams: 'ignored', fragment: 'ignored', matrixParams: 'ignored' }" (click)="narrow() && menuOpen.set(false)">
            <mat-icon>{{ item.icon }}</mat-icon><span>{{ item.text | t }}</span>
            @if (item.badge?.(); as count) { <span class="badge">{{ language.number(count) }}</span> }
          </a>
        }
      </nav>
    </ng-template>
  `,
  styles: `
    :host { display: flex; flex-direction: column; height: 100dvh; }
    .body { flex: 1; background: var(--pk-page); }
    .space { flex: 1; }
    mat-sidenav { --mat-sidenav-container-shape: 0; --mat-sidenav-container-text-color: var(--pk-text); width: 232px; border-radius: 0; border-inline-end: 1px solid var(--pk-border); }

    .brand { display: flex; align-items: center; color: inherit; font-weight: 700; font-size: 1.0625rem; text-decoration: none; overflow: hidden; white-space: nowrap; }
    .brand img { height: 40px; max-width: 170px; object-fit: contain; }

    .brand-bar { display: flex; align-items: center; gap: 8px; min-height: 60px; padding: 0 20px; font-size: 0.875rem; color: var(--pk-on-brand); background: linear-gradient(180deg, var(--pk-brand-light), var(--pk-brand)); }
    .brand-bar button { --mat-button-text-label-text-color: var(--pk-on-brand); --mat-icon-button-icon-color: var(--pk-on-brand); --mat-button-text-state-layer-color: var(--pk-on-brand); --mat-icon-button-state-layer-color: var(--pk-on-brand); }
    .brand-bar pk-notification-bell { --mat-icon-button-icon-color: var(--pk-on-brand); }

    .white-bar { position: sticky; top: 0; z-index: 2; display: flex; align-items: center; gap: 8px; min-height: 64px; padding: 0 20px; background: var(--pk-surface); border-bottom: 2px solid var(--pk-gold-line); }
    .white-bar button { --mat-button-text-label-text-color: var(--pk-text); }
    .white-bar .leave { --mat-icon-button-icon-color: var(--pk-brand); }
    .where { white-space: nowrap; }
    .search { display: flex; align-items: center; gap: 8px; flex: 0 1 400px; min-width: 0; height: 40px; margin-inline: 24px; padding-inline: 10px 4px; border: 1px solid var(--pk-control-border); border-radius: var(--pk-radius); color: var(--pk-text-muted); }
    .search:focus-within { border-color: var(--pk-brand); box-shadow: 0 0 0 1px var(--pk-brand); }
    .search input { flex: 1; min-width: 0; border: 0; outline: 0; background: none; font: inherit; color: var(--pk-text); }
    .search button { --mat-button-filled-container-height: 32px; --mat-button-filled-label-text-size: 0.8125rem; --mat-button-filled-horizontal-padding: 12px; flex: none; }
    .person { display: flex; align-items: center; gap: 8px; }
    .avatar { display: inline-grid; place-items: center; width: 32px; height: 32px; margin-inline-end: 8px; border-radius: 50%; border: 1px solid var(--pk-gold); background: var(--pk-brand-tint); color: var(--pk-brand); font-weight: 600; }

    .side-head { display: flex; align-items: center; gap: 4px; min-height: 64px; padding: 0 8px; }
    .greeting { display: grid; gap: 2px; padding: 8px 18px 12px; }
    .greeting span { font-size: 0.8125rem; color: var(--pk-text-muted); }

    nav { display: grid; gap: 2px; padding-block: 8px; }
    nav a { display: flex; align-items: center; gap: 12px; min-height: 42px; padding: 4px 14px; border-inline-start: 4px solid transparent; color: var(--pk-text); font-size: 0.875rem; text-decoration: none; }
    nav a:hover { background: var(--pk-neutral-bg); }
    nav a:focus-visible { outline: 2px solid var(--pk-brand); outline-offset: -2px; }
    nav a.active { border-color: var(--pk-brand); background: var(--pk-brand-tint); color: var(--pk-brand); font-weight: 500; }
    .grey nav a.active { background: var(--pk-neutral-bg); }
    nav mat-icon { flex: none; font-size: 20px; width: 20px; height: 20px; color: var(--pk-text-muted); }
    nav .active mat-icon { color: var(--pk-brand); }
    .badge { margin-inline-start: auto; padding: 1px 8px; border-radius: 99px; background: var(--pk-gold); color: var(--pk-on-gold); font-size: 0.75rem; font-weight: 600; }

    .dev { margin: 0; padding: 4px 16px; font-size: 0.75rem; color: var(--pk-text-muted); }
    .only-narrow { display: none; }
    @media (max-width: 900px) { .search { margin-inline: 4px; } .search button, .where { display: none; } }
    @media (max-width: 600px) { .who, .person mat-icon { display: none; } .only-narrow { display: inline-block; } .brand-bar, .white-bar { padding: 0 8px; gap: 2px; } }
  `,
})
export class Shell {
  readonly title = input.required<string>();
  readonly items = input.required<NavItem[]>();
  /** Fixes the layout. Left out, it follows Web:Layout in the portal settings. */
  readonly layout = input<ShellLayout>();
  /** Logo for white backgrounds, used by the side layout. */
  readonly logo = input<string>();
  /** Logo for the brand bar, used by the top layout. */
  readonly logoOnBrand = input<string>();
  /** Side layout: number under the greeting. */
  readonly pending = input<number>();
  /** Side layout: list page that receives ?search= and ?advanced=1. Leave out to hide the search box. */
  readonly searchLink = input<string>();

  protected readonly language = inject(LanguageService);
  protected readonly auth = inject(AuthService);
  private readonly settings = inject(ShellSettings);
  private readonly router = inject(Router);

  protected readonly side = computed(() => (this.layout() ?? this.settings.layout()) === 'side');
  protected readonly logoUrl = computed(() => (this.side() ? this.logo() : this.logoOnBrand()));
  protected readonly narrow = toSignal(inject(BreakpointObserver).observe('(max-width: 900px)').pipe(map((r) => r.matches)), { initialValue: false });
  protected readonly menuOpen = signal(!this.narrow());
  protected readonly visibleItems = computed(() => this.items().filter((i) => this.auth.hasRole(...(i.roles ?? []))));
  private readonly url = toSignal(
    this.router.events.pipe(filter((e) => e instanceof NavigationEnd), map((e) => e.urlAfterRedirects)),
    { initialValue: this.router.url },
  );
  protected readonly current = computed(() => this.items().find((i) => this.url().split('?')[0].startsWith(i.link))?.text ?? this.title());
  protected readonly name = this.auth.me()?.name ?? '';
  protected readonly initial = this.name.charAt(0);

  protected search(text: string, advanced = false): void {
    const queryParams = { search: text.trim() || null, advanced: advanced ? 1 : null };
    void this.router.navigate([this.searchLink()], { queryParams });
  }
}

@Component({
  selector: 'pk-not-allowed',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [TranslatePipe],
  template: `<div class="pk-page"><section class="pk-card"><h1>{{ 'kit.notAllowed.title' | t }}</h1><p>{{ 'kit.notAllowed.body' | t }}</p></section></div>`,
})
export class NotAllowed {}
