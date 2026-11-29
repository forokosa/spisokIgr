import {
  HttpBackend,
  HttpErrorResponse,
  HttpEvent,
  HttpEventType,
  HttpHandlerFn,
  HttpInterceptorFn,
  HttpRequest,
} from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, filter, finalize, map, Observable, of, shareReplay, switchMap, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { SessionLifecycle } from '../auth/session-lifecycle';

/**
 * Эндпоинты, на 401 которых refresh не выполняется: сами входят/выходят
 * или и есть refresh. GET /auth/me сюда НЕ входит — на холодном старте
 * истёкший access должен обновиться.
 */
const AUTH_EXCLUDED_PATHS = ['/auth/login', '/auth/register', '/auth/refresh', '/auth/logout'] as const;

function isApiUrl(url: string): boolean {
  return url === environment.apiUrl || url.startsWith(`${environment.apiUrl}/`);
}

function isAuthEndpoint(url: string): boolean {
  const path = url.slice(environment.apiUrl.length).split('?')[0];
  return (AUTH_EXCLUDED_PATHS as readonly string[]).includes(path);
}

/**
 * Единый refresh на все параллельные 401 (как RefreshCoordinator в эталоне):
 * первый 401 запускает POST /auth/refresh, остальные ждут тот же результат.
 * Неудачный refresh помечает сессию «сломанной» до следующего входа, чтобы
 * не долбить сервер, и сообщает SessionLifecycle «сессия истекла».
 * Запрос идёт через HttpBackend — мимо интерсепторов, без рекурсии.
 */
@Injectable({ providedIn: 'root' })
export class RefreshCoordinator {
  private readonly backend = inject(HttpBackend);
  private readonly lifecycle = inject(SessionLifecycle);

  private inflight: Observable<boolean> | null = null;
  private broken = false;

  constructor() {
    this.lifecycle.sessionRestored$.subscribe(() => {
      this.broken = false;
    });
  }

  tryRefresh(): Observable<boolean> {
    if (this.broken) {
      return of(false);
    }
    if (this.inflight !== null) {
      return this.inflight;
    }

    const request = new HttpRequest('POST', `${environment.apiUrl}/auth/refresh`, null, {
      withCredentials: true,
    });

    this.inflight = this.backend.handle(request).pipe(
      filter((event) => event.type === HttpEventType.Response),
      map(() => true),
      catchError(() => {
        this.broken = true;
        this.lifecycle.notifySessionExpired();
        return of(false);
      }),
      finalize(() => {
        this.inflight = null;
      }),
      shareReplay({ bufferSize: 1, refCount: false }),
    );

    return this.inflight;
  }
}

interface UnauthorizedDeps {
  refresh: RefreshCoordinator;
  lifecycle: SessionLifecycle;
  router: Router;
}

function handleUnauthorized(
  request: HttpRequest<unknown>,
  next: HttpHandlerFn,
  error: HttpErrorResponse,
  { refresh, lifecycle, router }: UnauthorizedDeps,
): Observable<HttpEvent<unknown>> {
  return refresh.tryRefresh().pipe(
    switchMap((refreshed) => {
      if (!refreshed) {
        // Во время холодного старта навигацией управляют guards.
        if (!lifecycle.initializing) {
          const current = router.url;
          const onGuestPage = current.startsWith('/login') || current.startsWith('/register');
          void router.navigate(['/login'], {
            queryParams: onGuestPage || current === '/' ? undefined : { redirect: current },
          });
        }
        return throwError(() => error);
      }
      return next(request);
    }),
  );
}

/**
 * Каждый запрос к API уходит с withCredentials — браузер прикладывает
 * HttpOnly-cookie access_token (токен в каждом авторизуемом запросе).
 * На 401 защищённого метода — один общий refresh и повтор исходного запроса.
 */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  if (!isApiUrl(request.url)) {
    return next(request);
  }

  // Зависимости берутся здесь: внутри catchError контекста внедрения уже нет.
  const deps: UnauthorizedDeps = {
    refresh: inject(RefreshCoordinator),
    lifecycle: inject(SessionLifecycle),
    router: inject(Router),
  };
  const apiRequest = request.clone({ withCredentials: true });

  return next(apiRequest).pipe(
    catchError((error: unknown) => {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        !isAuthEndpoint(apiRequest.url)
      ) {
        return handleUnauthorized(apiRequest, next, error, deps);
      }
      return throwError(() => error);
    }),
  );
};
