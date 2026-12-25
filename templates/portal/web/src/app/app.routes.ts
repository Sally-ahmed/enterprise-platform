import { Routes } from '@angular/router';
import { NotAllowed, requireRole } from '@platform/ui-kit';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'home' },
  { path: 'home', loadComponent: () => import('./home.page').then((m) => m.HomePage) },
  { path: 'dashboard', loadComponent: () => import('./dashboard.page').then((m) => m.DashboardPage) },
  { path: 'inbox', canActivate: [requireRole('Portal.Reader')], loadComponent: () => import('./inbox.page').then((m) => m.InboxPage) },
  { path: 'requests', loadComponent: () => import('./requests/list.page').then((m) => m.ListPage) },
  { path: 'requests/new', loadComponent: () => import('./requests/edit.page').then((m) => m.EditPage) },
  { path: 'requests/:id', loadComponent: () => import('./requests/detail.page').then((m) => m.DetailPage) },
  { path: 'requests/:id/edit', loadComponent: () => import('./requests/edit.page').then((m) => m.EditPage) },
  { path: 'health', canActivate: [requireRole('Platform.Operator')], loadComponent: () => import('./health.page').then((m) => m.HealthPage) },
  { path: 'not-allowed', component: NotAllowed },
  { path: '**', redirectTo: 'home' },
];
