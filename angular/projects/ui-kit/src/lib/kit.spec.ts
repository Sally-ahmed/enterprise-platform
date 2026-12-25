import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ApprovalActions, ApprovalTimeline } from './approvals';
import { AuthService } from './auth';
import { CategoryCards } from './category-cards';
import { BarList } from './dashboard';
import { DataTable } from './data-table';
import { localPath, nameFrom } from './download';
import { FileUpload } from './file-upload';
import { DynamicForm, FormValue } from './form';
import { ErrorMessages, authInterceptor, errorInterceptor } from './http';
import { KIT_TEXT } from './kit-text';
import { LanguageService } from './language';
import { Approval } from './models';
import { ServiceHealth } from './service-health';
import { Shell } from './shell';

const approval: Approval = {
  id: 'a1', application: 'p', reference: 'PR-1', title: 'Laptops', link: '/requests/1', requester: { id: 'u', name: 'Sara', email: null },
  status: 'Pending', currentStep: 2, version: 2, createdAt: '2026-01-01T00:00:00Z', completedAt: null, canDecide: true,
  steps: [
    { order: 1, nameEn: 'Manager', nameAr: 'المدير', assigneeName: null, assigneeRole: 'M', decision: 'Approve', decidedBy: 'Omar', decidedAt: '2026-01-02T00:00:00Z', comment: 'Fine' },
    { order: 2, nameEn: 'Finance', nameAr: 'المالية', assigneeName: null, assigneeRole: 'F', decision: null, decidedBy: null, decidedAt: null, comment: null },
  ],
};

describe('ui-kit', () => {
  let language: LanguageService;
  let http: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    language = TestBed.inject(LanguageService);
    http = TestBed.inject(HttpTestingController);
  });

  const textOf = (f: ComponentFixture<unknown>) => (f.nativeElement as HTMLElement).textContent ?? '';
  const click = (f: ComponentFixture<unknown>, label: string) => {
    const button = Array.from((f.nativeElement as HTMLElement).querySelectorAll('button')).find((b) => b.textContent?.includes(label));
    button!.click();
    f.detectChanges();
  };

  it('has both languages for every text', () => {
    for (const [key, text] of Object.entries(KIT_TEXT)) expect(text.en && text.ar, key).toBeTruthy();
  });

  it('switches language and page direction, and remembers the choice', () => {
    language.configure(['en', 'ar'], { hi: { en: 'Hi {name}', ar: 'أهلا {name}' } });
    expect(language.t('hi', { name: 'Ali' })).toBe('Hi Ali');
    language.use('ar');
    TestBed.tick();
    expect(language.t('hi', { name: 'Ali' })).toBe('أهلا Ali');
    expect(document.documentElement.dir).toBe('rtl');
    expect(language.number(1234.5)).toContain('1');
    language.configure(['en', 'ar'], {});
    expect(language.lang()).toBe('ar');
    language.configure(['en'], {});
    expect(language.lang()).toBe('en');
  });

  it('reads file names and recognises links to other sites', () => {
    expect(nameFrom("attachment; filename=x.pdf; filename*=UTF-8''%D8%B9%D9%82%D8%AF.pdf")).toBe('عقد.pdf');
    expect(nameFrom('attachment; filename="a b.pdf"')).toBe('a b.pdf');
    expect(nameFrom(null)).toBeNull();
    expect(localPath('/requests/1?x=2')).toBe('/requests/1?x=2');
    expect(localPath('https://other.test/requests/1')).toBeNull();
  });

  it('form blocks invalid input and emits valid input', () => {
    const f = TestBed.createComponent(DynamicForm);
    f.componentRef.setInput('fields', [
      { key: 'title', text: 'Title', type: 'text', required: true, maxLength: 5 },
      { key: 'amount', text: 'Amount', type: 'number', min: 1 },
    ]);
    const sent: FormValue[] = [];
    f.componentInstance.submitted.subscribe((v) => sent.push(v));
    f.detectChanges();
    f.componentRef.setInput('value', { title: '   ', amount: 0 });
    f.detectChanges();
    f.componentInstance.submit();
    f.detectChanges();
    expect(sent).toEqual([]);
    expect(textOf(f)).toContain('This field is required.');
    expect(textOf(f)).toContain('Enter 1 or more.');
    f.componentRef.setInput('value', { title: 'ok', amount: 2 });
    f.detectChanges();
    f.componentInstance.submit();
    expect(sent).toEqual([{ title: 'ok', amount: 2 }]);
  });

  it('table loads, filters, and offers a retry after an error', () => {
    const f = TestBed.createComponent(DataTable<{ name: string }>);
    f.componentRef.setInput('url', '/api/things');
    f.componentRef.setInput('columns', [{ key: 'name', text: 'Name', value: (r: { name: string }) => r.name }]);
    f.detectChanges();
    http.expectOne((r) => r.url === '/api/things' && r.params.get('page') === '1').flush({ items: [{ name: 'Chair' }], total: 1, page: 1, pageSize: 20 });
    f.detectChanges();
    expect(textOf(f)).toContain('Chair');
    f.componentInstance.reload();
    f.detectChanges();
    http.expectOne((r) => r.url === '/api/things').flush({}, { status: 500, statusText: 'x' });
    f.detectChanges();
    click(f, 'Try again');
    http.expectOne((r) => r.url === '/api/things').flush({ items: [], total: 0, page: 1, pageSize: 20 });
    f.detectChanges();
    expect(textOf(f)).toContain('Nothing to show here yet.');
  });

  it('table rows offer only the actions that apply, and pages through the results', () => {
    const f = TestBed.createComponent(DataTable<{ name: string; open: boolean }>);
    const done: string[] = [];
    f.componentRef.setInput('url', '/api/things');
    f.componentRef.setInput('columns', [{ key: 'name', text: 'Name', value: (r: { name: string }) => r.name }]);
    f.componentRef.setInput('actions', [
      { text: 'Go', icon: 'check', kind: 'approve', show: (r: { open: boolean }) => r.open, run: (r: { name: string }) => done.push(r.name) },
    ]);
    f.componentRef.setInput('initial', { search: 'x', department: 'IT', advanced: '1' });
    f.detectChanges();
    const first = http.expectOne((r) => r.url === '/api/things');
    expect(first.request.params.get('search')).toBe('x');
    expect(first.request.params.get('department')).toBe('IT');
    expect(first.request.params.has('advanced')).toBe(false);
    first.flush({ items: [{ name: 'a', open: true }, { name: 'b', open: false }], total: 40, page: 1, pageSize: 15 });
    f.detectChanges();
    const root = f.nativeElement as HTMLElement;
    expect(root.querySelectorAll('button.approve')).toHaveLength(1);
    click(f, 'Go');
    expect(done).toEqual(['a']);
    expect(textOf(f)).toContain('Page 1 of 3 (Total: 40)');
    root.querySelector<HTMLButtonElement>('[aria-label="Next page"]')!.click();
    f.detectChanges();
    expect(http.expectOne((r) => r.url === '/api/things').request.params.get('page')).toBe('2');
  });

  it('category cards link to their list and mark the chosen one', () => {
    const f = TestBed.createComponent(CategoryCards);
    const card = { text: 'IT', description: 'Devices', icon: 'devices', link: '/requests', queryParams: { department: 'IT' } };
    f.componentRef.setInput('items', [card, { ...card, text: 'HR' }]);
    f.componentRef.setInput('selected', 1);
    f.detectChanges();
    const links = (f.nativeElement as HTMLElement).querySelectorAll('a');
    expect(links[0].getAttribute('href')).toBe('/requests?department=IT');
    expect(Array.from(links).map((a) => a.classList.contains('selected'))).toEqual([false, true]);
  });

  it('shell shows menu items by role, in both layouts', () => {
    const auth = TestBed.inject(AuthService);
    auth.me.set({ id: 'u', name: 'Sara', roles: ['A'] });
    for (const layout of ['top', 'side'] as const) {
      const f = TestBed.createComponent(Shell);
      f.componentRef.setInput('title', 'My portal');
      f.componentRef.setInput('layout', layout);
      f.componentRef.setInput('pending', 4);
      f.componentRef.setInput('items', [
        { text: 'Mine', icon: 'home', link: '/a', roles: ['A'], badge: () => 7 },
        { text: 'Hidden', icon: 'home', link: '/b', roles: ['B'] },
      ]);
      f.detectChanges();
      expect(textOf(f)).toContain('Mine');
      expect(textOf(f)).toContain('7');
      expect(textOf(f)).not.toContain('Hidden');
      expect(textOf(f)).toContain(layout === 'side' ? 'Welcome back, Sara' : 'Welcome, Sara');
      f.destroy();
    }
  });

  it('service health shows what is wrong, and says so when the monitor itself is down', () => {
    const service = {
      name: 'Approvals', status: 'Down', since: '2026-01-01T00:00:00Z', checkedAt: '2026-01-01T00:01:00Z', responseMs: 12, detail: 'database', version: '1.2.0+abc',
      startedAt: null, components: [{ name: 'database', status: 'Down', detail: 'Cannot connect.' }, { name: 'myQueue', status: 'Up', detail: null }], uptime24h: 99.5, uptime30d: null,
    };
    const f = TestBed.createComponent(ServiceHealth);
    f.detectChanges();
    http.expectOne('/platform/monitor/api/status').flush({ overall: 'Down', now: '2026-01-01T00:01:00Z', intervalSeconds: 30, services: [service], events: [] });
    f.detectChanges();
    for (const text of ['Some services are down', 'Approvals', 'Cannot connect.', 'myQueue', '99.5%', '1.2.0']) expect(textOf(f)).toContain(text);
    expect(textOf(f)).not.toContain('+abc');
    click(f, 'Check now');
    http.expectOne('/platform/monitor/api/status/check').flush(null, { status: 502, statusText: 'Bad gateway' });
    f.detectChanges();
    expect(textOf(f)).toContain('The monitor cannot be reached');
    expect(textOf(f)).not.toContain('Approvals');
    f.destroy();
  });

  it('timeline shows who decided and who is next', () => {
    const f = TestBed.createComponent(ApprovalTimeline);
    f.componentRef.setInput('approval', approval);
    f.detectChanges();
    expect(textOf(f)).toContain('Omar');
    expect(textOf(f)).toContain('Waiting for Finance');
  });

  it('rejecting needs a comment', () => {
    const f = TestBed.createComponent(ApprovalActions);
    f.componentRef.setInput('approvalId', 'a1');
    f.detectChanges();
    const url = '/platform/approvals/api/requests/a1';
    http.expectOne(url).flush(approval);
    f.detectChanges();
    click(f, 'Reject');
    http.expectNone(`${url}/decision`);
    expect(textOf(f)).toContain('Write a comment');
    click(f, 'Approve');
    const req = http.expectOne(`${url}/decision`);
    expect(req.request.body).toEqual({ decision: 'Approve', comment: '', version: 2 });
    req.flush({ ...approval, canDecide: false });
    f.detectChanges();
    expect(textOf(f).trim()).toBe('');
  });

  it('upload shows the reason a file was refused', () => {
    const f = TestBed.createComponent(FileUpload);
    f.detectChanges();
    const send = (name: string) => {
      const picker = (f.nativeElement as HTMLElement).querySelector('input')!;
      Object.defineProperty(picker, 'files', { value: [new File(['x'], name)], configurable: true });
      picker.dispatchEvent(new Event('change'));
      f.detectChanges();
      return http.expectOne('/platform/files/api/files');
    };
    send('bad.pdf').flush({ code: 'file_type' }, { status: 400, statusText: 'x' });
    f.detectChanges();
    expect(textOf(f)).toContain('bad.pdf: This file type is not allowed');
    const good = send('good.pdf');
    expect(f.componentInstance.busy()).toBe(true);
    good.flush({ id: '1', fileName: 'good.pdf', size: 2048 });
    f.detectChanges();
    expect(f.componentInstance.busy()).toBe(false);
    expect(f.componentInstance.files()).toHaveLength(1);
    expect(textOf(f)).toContain('2 KB');
  });

  it('bars are sized against the largest value', () => {
    const f = TestBed.createComponent(BarList);
    f.componentRef.setInput('items', [{ label: 'IT', value: 100, text: '100' }, { label: 'HR', value: 50, text: '50' }]);
    f.detectChanges();
    const widths = Array.from((f.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('.bar')).map((b) => b.style.inlineSize);
    expect(widths).toEqual(['75%', '37.5%']);
  });
});

describe('sign-in and errors', () => {
  it('sends the token only to our own APIs and translates errors', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor, errorInterceptor])), provideHttpClientTesting(), provideRouter([])],
    });
    const auth = TestBed.inject(AuthService);
    const http = TestBed.inject(HttpTestingController);
    const client = TestBed.inject(HttpClient);
    const next = () => new Promise((r) => setTimeout(r));

    const started = auth.start({ authMode: 'dev', languages: ['en'] }, [{ id: 'سارة', name: 'سارة', roles: ['A'] }]);
    await next();
    const me = http.expectOne('/api/me');
    expect(me.request.headers.get('Authorization')).toMatch(/^Dev /);
    me.flush({ id: 'x', name: 'x', roles: ['A'] });
    await started;
    expect(auth.hasRole('A')).toBe(true);
    expect(auth.hasRole('B')).toBe(false);

    const outside = firstValueFrom(client.get('https://other.test/api/x'));
    await next();
    const req = http.expectOne('https://other.test/api/x');
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({});
    await outside;

    const failed = firstValueFrom(client.get('/api/x')).catch((e: unknown) => TestBed.inject(ErrorMessages).describe(e));
    await next();
    http.expectOne('/api/x').flush({ code: 'already_decided' }, { status: 409, statusText: 'x' });
    expect(await failed).toContain('Someone else has already acted');
  });
});
