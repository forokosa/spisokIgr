import { Injectable } from '@angular/core';
import { Observable, Subject } from 'rxjs';

/**
 * События жизненного цикла сессии (как в эталоне PR #6). Развязывает
 * AuthService и интерсептор: интерсептор сообщает «сессия истекла»
 * (refresh не удался), AuthService — «сессия восстановлена» (успешный вход).
 * Флаг initializing не даёт интерсептору уводить на /login во время
 * холодного старта, пока выполняется GET /auth/me.
 */
@Injectable({ providedIn: 'root' })
export class SessionLifecycle {
  private readonly sessionExpiredSubject = new Subject<void>();
  private readonly sessionRestoredSubject = new Subject<void>();
  private initDone = false;

  readonly sessionExpired$: Observable<void> = this.sessionExpiredSubject.asObservable();
  readonly sessionRestored$: Observable<void> = this.sessionRestoredSubject.asObservable();

  get initializing(): boolean {
    return !this.initDone;
  }

  notifySessionExpired(): void {
    this.sessionExpiredSubject.next();
  }

  markSessionRestored(): void {
    this.sessionRestoredSubject.next();
  }

  markInitDone(): void {
    this.initDone = true;
  }
}
