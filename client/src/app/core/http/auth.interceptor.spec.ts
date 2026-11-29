import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { SessionLifecycle } from '../auth/session-lifecycle';
import { authInterceptor } from './auth.interceptor';

const GAMES = `${environment.apiUrl}/games`;
const REFRESH = `${environment.apiUrl}/auth/refresh`;
const UNAUTHORIZED = { status: 401, statusText: 'Unauthorized' };

describe('authInterceptor', () => {
  let httpMock: HttpTestingController;
  let http: HttpClient;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    http = TestBed.inject(HttpClient);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('отправляет cookie и повторяет запрос после refresh при 401', async () => {
    const response = firstValueFrom(http.get(GAMES));

    const first = httpMock.expectOne(GAMES);
    expect(first.request.withCredentials).toBeTrue();
    first.flush({ message: 'Не авторизован' }, UNAUTHORIZED);

    const refresh = httpMock.expectOne(REFRESH);
    expect(refresh.request.method).toBe('POST');
    expect(refresh.request.withCredentials).toBeTrue();
    refresh.flush(null, { status: 204, statusText: 'No Content' });

    httpMock.expectOne(GAMES).flush({ ok: true });

    await expectAsync(response).toBeResolvedTo({ ok: true } as never);
  });

  it('делает один refresh на несколько параллельных 401', async () => {
    const a = firstValueFrom(http.get(GAMES));
    const b = firstValueFrom(http.get(`${environment.apiUrl}/profile`));

    httpMock.expectOne(GAMES).flush({}, UNAUTHORIZED);
    httpMock.expectOne(`${environment.apiUrl}/profile`).flush({}, UNAUTHORIZED);

    httpMock.expectOne(REFRESH).flush(null, { status: 204, statusText: 'No Content' });

    httpMock.expectOne(GAMES).flush({ a: 1 });
    httpMock.expectOne(`${environment.apiUrl}/profile`).flush({ b: 2 });

    await expectAsync(a).toBeResolved();
    await expectAsync(b).toBeResolved();
  });

  it('при неудачном refresh сообщает об истечении сессии и уводит на /login', async () => {
    const lifecycle = TestBed.inject(SessionLifecycle);
    const router = TestBed.inject(Router);
    lifecycle.markInitDone();
    const expired = jasmine.createSpy('expired');
    lifecycle.sessionExpired$.subscribe(expired);
    const navigate = spyOn(router, 'navigate').and.resolveTo(true);

    const response = firstValueFrom(http.get(GAMES));
    httpMock.expectOne(GAMES).flush({}, UNAUTHORIZED);
    httpMock.expectOne(REFRESH).flush({}, UNAUTHORIZED);

    await expectAsync(response).toBeRejected();
    expect(expired).toHaveBeenCalledTimes(1);
    expect(navigate).toHaveBeenCalledWith(['/login'], jasmine.anything());
  });

  it('не пытается обновить сессию на auth-эндпоинтах', async () => {
    const response = firstValueFrom(
      http.post(`${environment.apiUrl}/auth/login`, { login: 'x', password: 'y' }),
    );

    httpMock
      .expectOne(`${environment.apiUrl}/auth/login`)
      .flush({ message: 'Неверный логин или пароль' }, UNAUTHORIZED);

    await expectAsync(response).toBeRejected();
    httpMock.expectNone(REFRESH);
  });
});
