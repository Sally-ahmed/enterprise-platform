import { Directionality } from '@angular/cdk/bidi';
import { DOCUMENT, Injectable, Pipe, PipeTransform, computed, effect, inject, signal } from '@angular/core';
import { KIT_TEXT } from './kit-text';

export type Lang = 'en' | 'ar';
export type Text = Record<Lang, string>;
export type Dictionary = Record<string, Text>;

const STORAGE_KEY = 'pk-lang';

/** Current language, text lookup and page direction. Switching is instant and needs no reload. */
@Injectable({ providedIn: 'root' })
export class LanguageService {
  private readonly document = inject(DOCUMENT);
  private readonly directionality = inject(Directionality);
  private readonly dictionary: Dictionary = { ...KIT_TEXT };

  readonly available = signal<Lang[]>(['en', 'ar']);
  readonly lang = signal<Lang>('en');
  readonly dir = computed(() => (this.lang() === 'ar' ? 'rtl' : 'ltr'));
  /** Locale for Intl formatting. Arabic keeps Western digits; change here if you want Arabic-Indic. */
  readonly locale = computed(() => (this.lang() === 'ar' ? 'ar-u-nu-latn-ca-gregory' : 'en-GB'));

  constructor() {
    effect(() => {
      const root = this.document.documentElement;
      root.lang = this.lang();
      root.dir = this.dir();
      this.directionality.valueSignal.set(this.dir());
      this.directionality.change.emit(this.dir());
    });
  }

  configure(languages: Lang[], dictionary: Dictionary): void {
    Object.assign(this.dictionary, dictionary);
    this.available.set(languages);
    const saved = localStorage.getItem(STORAGE_KEY) as Lang | null;
    this.lang.set(saved && languages.includes(saved) ? saved : languages[0]);
  }

  use(lang: Lang): void {
    localStorage.setItem(STORAGE_KEY, lang);
    this.lang.set(lang);
  }

  /** Text for a key, with {name} placeholders filled. Unknown keys show as the key, so gaps are easy to spot. */
  t(key: string, params?: Record<string, string | number>): string {
    const text = this.dictionary[key]?.[this.lang()] ?? key;
    return params ? text.replace(/\{(\w+)\}/g, (_, name: string) => String(params[name] ?? '')) : text;
  }

  has(key: string): boolean {
    return key in this.dictionary;
  }

  pick(text: Text): string {
    return text[this.lang()];
  }

  date(value: string | null | undefined, withTime = false): string {
    if (!value) return '';
    return new Intl.DateTimeFormat(this.locale(), withTime ? { dateStyle: 'medium', timeStyle: 'short' } : { dateStyle: 'medium' }).format(new Date(value));
  }

  number(value: number, options?: Intl.NumberFormatOptions): string {
    return new Intl.NumberFormat(this.locale(), options).format(value);
  }
}

/** {{ 'some.key' | t }} */
@Pipe({ name: 't', pure: false })
export class TranslatePipe implements PipeTransform {
  private readonly language = inject(LanguageService);
  transform(key: string, params?: Record<string, string | number>): string {
    return this.language.t(key, params);
  }
}
