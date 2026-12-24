import { FIELDS, STATUSES } from './requests/models';
import { TEXT } from './text';

describe('portal text', () => {
  it('has both languages for every text', () => {
    for (const [key, text] of Object.entries(TEXT)) expect(text.en && text.ar, key).toBeTruthy();
  });

  it('covers every status, field and option', () => {
    const used = [...STATUSES.map((s) => `status.${s}`), ...FIELDS.flatMap((f) => [f.text, ...(f.options ?? []).map((o) => o.text)])];
    for (const key of used) expect(TEXT[key], key).toBeDefined();
  });
});
