import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { EnvironmentProviders, inject, makeEnvironmentProviders, provideAppInitializer } from '@angular/core';
import { MatIconRegistry } from '@angular/material/icon';
import { AuthService, DevUser, RuntimeConfig } from './auth';
import { authInterceptor, errorInterceptor } from './http';
import { Dictionary, LanguageService } from './language';
import { ShellSettings } from './shell-settings';

export interface PlatformOptions {
  /** Your portal's own text, added to the library's. */
  text: Dictionary;
  /** People offered by the user switcher. Ignored unless the API runs in development mode. */
  devUsers?: DevUser[];
}

/** Everything a portal needs: configuration, sign-in, tokens, errors and languages. */
export function providePlatform(options: PlatformOptions): EnvironmentProviders {
  return makeEnvironmentProviders([
    provideHttpClient(withInterceptors([authInterceptor, errorInterceptor])),
    provideAppInitializer(async () => {
      const auth = inject(AuthService);
      const language = inject(LanguageService);
      const shell = inject(ShellSettings);
      inject(MatIconRegistry).setDefaultFontSetClass('material-icons-outlined', 'mat-ligature-font');
      const res = await fetch('/config.json');
      if (!res.ok) throw new Error(`Cannot load /config.json (${res.status})`);
      const config = (await res.json()) as RuntimeConfig;
      if (config.layout) shell.layout.set(config.layout);
      language.configure(config.languages, options.text);
      await auth.start(config, options.devUsers ?? []);
    }),
  ]);
}
