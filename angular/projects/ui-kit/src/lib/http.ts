import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { MatSnackBar } from '@angular/material/snack-bar';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth';
import { LanguageService } from './language';

/** Set on a request when the component shows its own error. */
export const HANDLE_ERROR_LOCALLY = new HttpContextToken<boolean>(() => false);

/** Adds the user's token to our own APIs only. */
export const authInterceptor: HttpInterceptorFn = (req, next) =>
  from(inject(AuthService).headerFor(req.url)).pipe(
    switchMap((value) => next(value ? req.clone({ setHeaders: { Authorization: value } }) : req)),
  );

/** Turns API errors into a translated message. */
@Injectable({ providedIn: 'root' })
export class ErrorMessages {
  private readonly language = inject(LanguageService);
  private readonly snack = inject(MatSnackBar);

  describe(e: unknown): string {
    if (!(e instanceof HttpErrorResponse) || e.status === 0) return this.language.t('error.offline');
    const code: unknown = e.error?.code;
    if (typeof code === 'string' && this.language.has(`error.${code}`)) return this.language.t(`error.${code}`);
    if (e.status === 403) return this.language.t('error.forbidden');
    if (e.status === 404) return this.language.t('error.not_found');
    if (e.status === 400) return this.language.t('error.invalid');
    return this.language.t('error.unexpected', { trace: e.error?.traceId ?? e.status });
  }

  show(e: unknown): void {
    this.snack.open(this.describe(e), this.language.t('kit.dismiss'), { duration: 8000, direction: this.language.dir() });
  }
}

export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  const messages = inject(ErrorMessages);
  return next(req).pipe(
    catchError((e: unknown) => {
      if (!req.context.get(HANDLE_ERROR_LOCALLY)) messages.show(e);
      return throwError(() => e);
    }),
  );
};
