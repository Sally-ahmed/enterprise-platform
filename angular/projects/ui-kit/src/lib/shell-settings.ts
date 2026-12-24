import { Injectable, signal } from '@angular/core';

/** top: brand bar across the page. side: logo and greeting in the menu, white bar with search. */
export type ShellLayout = 'top' | 'side';

@Injectable({ providedIn: 'root' })
export class ShellSettings {
  /** Set from Web:Layout in the portal API settings. */
  readonly layout = signal<ShellLayout>('top');
}
