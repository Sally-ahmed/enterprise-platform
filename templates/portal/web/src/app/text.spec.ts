import { TEXT } from './text';

describe('portal text', () => {
  it('has both languages for every text', () => {
    for (const [key, text] of Object.entries(TEXT)) expect(text.en && text.ar, key).toBeTruthy();
  });
});
