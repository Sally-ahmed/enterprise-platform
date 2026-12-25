import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { providePlatform } from '@platform/ui-kit';
import { routes } from './app.routes';
import { TEXT } from './text';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    providePlatform({
      text: TEXT,
      devUsers: [
        { id: 'sara', name: 'Sara (employee)', email: 'sara@example.test', roles: [] },
        { id: 'omar', name: 'Omar (manager)', email: 'omar@example.test', roles: ['Portal.Reader', 'Approver.Manager'] },
        { id: 'laila', name: 'Laila (finance)', email: 'laila@example.test', roles: ['Portal.Reader', 'Approver.Finance'] },
        { id: 'nour', name: 'Nour (operations)', email: 'nour@example.test', roles: ['Platform.Operator'] },
      ],
    }),
  ],
};
