import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { catchError, firstValueFrom, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { SessionLifecycle } from '../auth/session-lifecycle';
import { toApiError } from '../http/api-error';
import { LoginParams, MeDto, RegisterParams } from '../../shared/models';

/**
 * Сессия на клиенте (по эталону PR #6).
 *
 * Пользователь хранится ТОЛЬКО в памяти (signal) — никакого localStorage:
 * роль и логин нельзя подменить на клиенте, а источник истины — сервер.
 * При старте приложения initSession() запрашивает GET /auth/me: браузер сам
 * прикладывает HttpOnly-cookie; при истёкшем access интерсептор выполнит
 * refresh и повторит запрос. Логин и пароль отправляются один раз
 * (POST /auth/login или /auth/register), дальше каждый запрос несёт токен в cookie.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly lifecycle = inject(SessionLifecycle);
  private readonly baseUrl = `${environment.apiUrl}/auth`;

  private readonly currentUserState = signal<MeDto | null>(null);

  readonly currentUser = this.currentUserState.asReadonly();
  readonly isAuthenticated = computed(() => this.currentUserState() !== null);
  readonly isAdmin = computed(() => this.currentUserState()?.role === 'admin');

  constructor() {
    this.lifecycle.sessionExpired$.subscribe(() => this.resetSession());
  }

  /** Холодный старт: восстанавливает сессию по cookie. Ошибки не пробрасывает. */
  async initSession(): Promise<void> {
    try {
      await this.loadMe();
    } catch {
      // Сервер недоступен — стартуем как гость, guards отправят на /login.
      this.resetSession();
    } finally {
      this.lifecycle.markInitDone();
    }
  }

  async login(params: LoginParams): Promise<MeDto> {
    return this.establishSession(`${this.baseUrl}/login`, params);
  }

  async register(params: RegisterParams): Promise<MeDto> {
    return this.establishSession(`${this.baseUrl}/register`, params);
  }

  /** Выход: сервер отзывает refresh и чистит cookie; локальная сессия сбрасывается в любом случае. */
  async logout(): Promise<void> {
    try {
      await firstValueFrom(this.http.post<void>(`${this.baseUrl}/logout`, null));
    } catch {
      // Выход идемпотентен — ошибка сети не должна оставлять пользователя «внутри».
    } finally {
      this.resetSession();
    }
  }

  /** GET /auth/me. 401 (после неудачного refresh) — гость, null. */
  async loadMe(): Promise<MeDto | null> {
    try {
      const me = await firstValueFrom(this.http.get<MeDto>(`${this.baseUrl}/me`));
      this.currentUserState.set(me);
      return me;
    } catch (error: unknown) {
      const apiError = toApiError(error);
      if (apiError.status === 401) {
        this.resetSession();
        return null;
      }
      throw apiError;
    }
  }

  private async establishSession(url: string, body: unknown): Promise<MeDto> {
    const me = await firstValueFrom(
      this.http
        .post<MeDto>(url, body)
        .pipe(catchError((error: unknown) => throwError(() => toApiError(error)))),
    );
    this.currentUserState.set(me);
    this.lifecycle.markSessionRestored();
    return me;
  }

  private resetSession(): void {
    this.currentUserState.set(null);
  }
}
