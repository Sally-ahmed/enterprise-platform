import { ChangeDetectionStrategy, Component, computed, effect, inject, input, output, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { MatError, MatFormField, MatHint, MatLabel } from '@angular/material/form-field';
import { MatInput } from '@angular/material/input';
import { MatOption, MatSelect } from '@angular/material/select';
import { LanguageService, TranslatePipe } from './language';

export interface FormField {
  key: string;
  text: string;
  type: 'text' | 'textarea' | 'number' | 'date' | 'select';
  required?: boolean;
  maxLength?: number;
  min?: number;
  hint?: string;
  options?: { value: string; text: string }[];
  /** Takes the full row on wide screens. */
  wide?: boolean;
}

export type FormValue = Record<string, string | number | null>;

/** Builds a form from a list of fields. Put submit buttons inside the tag; they appear under the fields. */
@Component({
  selector: 'pk-form',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatError, MatFormField, MatHint, MatInput, MatLabel, MatOption, MatSelect, ReactiveFormsModule, TranslatePipe],
  template: `
    <form [formGroup]="form()" (ngSubmit)="submit()">
      <div class="grid">
        @for (f of fields(); track f.key) {
          <mat-form-field appearance="outline" [class.wide]="f.wide || f.type === 'textarea'">
            <mat-label>{{ f.text | t }}</mat-label>
            @switch (f.type) {
              @case ('textarea') { <textarea matInput rows="4" [formControlName]="f.key" [attr.maxlength]="f.maxLength ?? null"></textarea> }
              @case ('select') {
                <mat-select [formControlName]="f.key">
                  @for (o of f.options ?? []; track o.value) { <mat-option [value]="o.value">{{ o.text | t }}</mat-option> }
                </mat-select>
              }
              @case ('number') { <input matInput type="number" step="any" [formControlName]="f.key" /> }
              @default { <input matInput [type]="f.type" [formControlName]="f.key" [attr.maxlength]="f.maxLength ?? null" /> }
            }
            @if (f.hint) { <mat-hint>{{ f.hint | t }}</mat-hint> }
            <mat-error>{{ errorOf(f) }}</mat-error>
          </mat-form-field>
        }
      </div>
      <ng-content />
    </form>
  `,
  styles: `
    form { display: grid; gap: 16px; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(280px, 100%), 1fr)); gap: 8px 16px; }
    .wide { grid-column: 1 / -1; }
  `,
})
export class DynamicForm {
  readonly fields = input.required<FormField[]>();
  readonly value = input<FormValue>({});
  /** Emits only when every field is valid. */
  readonly submitted = output<FormValue>();
  private readonly language = inject(LanguageService);

  readonly form = computed(() => new FormGroup(Object.fromEntries(this.fields().map((f) => [f.key, new FormControl<string | number | null>(null, validators(f))]))));

  constructor() {
    effect(() => {
      const value = this.value();
      const form = this.form();
      untracked(() => form.patchValue(value));
    });
  }

  submit(): void {
    const form = this.form();
    form.markAllAsTouched();
    if (form.valid) this.submitted.emit(form.getRawValue());
  }

  protected errorOf(f: FormField): string {
    const c = this.form().controls[f.key];
    if (c.hasError('required') || c.hasError('blank')) return this.language.t('kit.required');
    if (c.hasError('min')) return this.language.t('kit.min', { min: f.min! });
    return c.hasError('maxlength') ? this.language.t('kit.maxLength', { max: f.maxLength! }) : '';
  }
}

const notBlank: ValidatorFn = (c) => (typeof c.value === 'string' && c.value !== '' && !c.value.trim() ? { blank: true } : null);

function validators(f: FormField): ValidatorFn[] {
  const list: ValidatorFn[] = [];
  if (f.required) list.push(Validators.required, notBlank);
  if (f.maxLength !== undefined) list.push(Validators.maxLength(f.maxLength));
  if (f.min !== undefined) list.push(Validators.min(f.min));
  return list;
}
