import { TEXT } from '../text';
import { FIELDS, STATUSES } from './models';

it('has text for every status, field and option', () => {
  const used = [...STATUSES.map((s) => `status.${s}`), ...FIELDS.flatMap((f) => [f.text, ...(f.options ?? []).map((o) => o.text)])];
  for (const key of used) expect(TEXT[key], key).toBeDefined();
});
