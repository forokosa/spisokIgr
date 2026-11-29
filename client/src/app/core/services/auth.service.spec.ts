import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { MeDto } from '../../shared/models';
import { SessionLifecycle } from '../auth/session-lifecycle';
import { AuthService } from './auth.service';

const API = `${environment.apiUrl}/auth`;

const ME: MeDto = {
  id: '11111111-1111-4111-8111-111111111111',
  login: 'player',
  fullName: 'Новый Игрок',
  email: 'player@gametrack.app',
  role: 'user',
};

describe('AuthService (cookie API)', () => {
  let service: AuthService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AuthService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('регистрирует аккаунт через POST и держит пользователя только в памяти', async () => {
    const loading = service.register({
      fullName: 'Новый Игрок',
      login: 'player',
      email: 'player@gametrack.app',
      password: 'password123',
      repeatPassword: 'password123',
    });

    const request = httpMock.expectOne(`${API}/register`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body.login).toBe('player');
    expect(request.request.body.repeatPassword).toBe('password123');
    expect(request.request.body.role).toBeUndefined();
    request.flush(ME, { status: 201, statusText: 'Created' });

    const me = await loading;

    expect(me.login).toBe('player');
    expect(service.isAuthenticated()).toBeTrue();
    expect(service.isAdmin()).toBeFalse();
    expect(localStorage.getItem('gametrack.session')).toBeNull();
  });

  it('преобразует 400 с ошибками полей в ApiError', async () => {
    const loading = service.register({
      fullName: 'A',
      login: 'p',
      email: 'bad',
      password: 'short',
      repeatPassword: 'short',
    });

    httpMock.expectOne(`${API}/register`).flush(
      { message: 'Данные заполнены неверно', errors: { login: ['Логин должен содержать от 3 до 50 символов'] } },
      { status: 400, statusText: 'Bad Request' },
    );

    await expectAsync(loading).toBeRejectedWith(
      jasmine.objectContaining({
        status: 400,
        errors: { login: ['Логин должен содержать от 3 до 50 символов'] },
      }),
    );
    expect(service.isAuthenticated()).toBeFalse();
  });

  it('преобразует конфликт логина в ApiError со статусом 409', async () => {
    const loading = service.register({
      fullName: 'Новый Игрок',
      login: 'demo',
      email: 'new@gametrack.app',
      password: 'password123',
      repeatPassword: 'password123',
    });

    httpMock
      .expectOne(`${API}/register`)
      .flush(
        { message: 'Пользователь с таким логином уже существует' },
        { status: 409, statusText: 'Conflict' },
      );

    await expectAsync(loading).toBeRejectedWithError('Пользователь с таким логином уже существует');
    expect(service.isAuthenticated()).toBeFalse();
  });

  it('выполняет вход по логину и паролю', async () => {
    const loading = service.login({ login: 'admin', password: 'admin1234' });

    const request = httpMock.expectOne(`${API}/login`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ login: 'admin', password: 'admin1234' });
    request.flush({ ...ME, login: 'admin', role: 'admin' });

    await loading;

    expect(service.isAdmin()).toBeTrue();
  });

  it('восстанавливает сессию через GET /me при старте', async () => {
    const lifecycle = TestBed.inject(SessionLifecycle);
    const loading = service.initSession();

    const request = httpMock.expectOne(`${API}/me`);
    expect(request.request.method).toBe('GET');
    request.flush(ME);

    await loading;
    expect(service.currentUser()?.fullName).toBe('Новый Игрок');
    expect(lifecycle.initializing).toBeFalse();
  });

  it('стартует гостем, если GET /me вернул 401', async () => {
    const loading = service.initSession();

    httpMock
      .expectOne(`${API}/me`)
      .flush({ message: 'Не авторизован' }, { status: 401, statusText: 'Unauthorized' });

    await loading;
    expect(service.isAuthenticated()).toBeFalse();
  });

  it('сбрасывает пользователя, когда сессия истекла', async () => {
    const login = service.login({ login: 'player', password: 'password123' });
    httpMock.expectOne(`${API}/login`).flush(ME);
    await login;

    TestBed.inject(SessionLifecycle).notifySessionExpired();

    expect(service.isAuthenticated()).toBeFalse();
  });

  it('вызывает logout и очищает сессию', async () => {
    const login = service.login({ login: 'player', password: 'password123' });
    httpMock.expectOne(`${API}/login`).flush(ME);
    await login;

    const logout = service.logout();
    const request = httpMock.expectOne(`${API}/logout`);
    expect(request.request.method).toBe('POST');
    request.flush(null, { status: 204, statusText: 'No Content' });

    await logout;
    expect(service.isAuthenticated()).toBeFalse();
  });
});
