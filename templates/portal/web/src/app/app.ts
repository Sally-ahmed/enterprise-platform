import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { NavItem, PendingApprovals, Shell } from '@platform/ui-kit';

@Component({
  selector: 'app-root',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [Shell],
  // Put the official logos in public/brand and add: logo="brand/logo.svg" logoOnBrand="brand/logo-white.svg"
  template: `<pk-shell title="app.title" [items]="items" [pending]="pending.count()" searchLink="/requests" />`,
})
export class App {
  protected readonly pending = inject(PendingApprovals);
  protected readonly items: NavItem[] = [
    { text: 'nav.home', icon: 'home', link: '/home' },
    { text: 'nav.dashboard', icon: 'dashboard', link: '/dashboard' },
    { text: 'nav.requests', icon: 'description', link: '/requests' },
    { text: 'nav.inbox', icon: 'check_circle', link: '/inbox', roles: ['Portal.Reader'], badge: this.pending.count },
    { text: 'nav.health', icon: 'monitor_heart', link: '/health', roles: ['Platform.Operator'] },
  ];
}
