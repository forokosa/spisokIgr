import { AuthSession, UserRole } from '../../shared/models';

/** Ключ хранения несекретных данных пользователя. */
export const SESSION_KEY = 'gametrack.session.v4';

function storageAvailable(): boolean {
  try {
    return typeof localStorage !== 'undefined';
  } catch {
    return false;
  }
}

function isRole(value: unknown): value is UserRole {
  return value === 'user' || value === 'admin';
}

/** Читает сохранённые данные пользователя, если они корректны. */
export function readSession(): AuthSession | null {
  if (!storageAvailable()) {
    return null;
  }
  try {
    const raw = localStorage.getItem(SESSION_KEY);
    if (!raw) {
      return null;
    }
    const parsed: unknown = JSON.parse(raw);
    if (
      typeof parsed === 'object' &&
      parsed !== null &&
      typeof (parsed as AuthSession).userId === 'string' &&
      typeof (parsed as AuthSession).email === 'string' &&
      typeof (parsed as AuthSession).name === 'string' &&
      isRole((parsed as AuthSession).role)
    ) {
      return parsed as AuthSession;
    }
    localStorage.removeItem(SESSION_KEY);
    return null;
  } catch {
    return null;
  }
}

/** Сохраняет несекретные данные пользователя. */
export function writeSession(session: AuthSession): void {
  if (!storageAvailable()) {
    return;
  }
  try {
    localStorage.setItem(SESSION_KEY, JSON.stringify(session));
  } catch (error) {
    console.warn('[session-store] Не удалось сохранить сессию.', error);
  }
}

/** Удаляет данные пользователя. */
export function clearSession(): void {
  if (!storageAvailable()) {
    return;
  }
  localStorage.removeItem(SESSION_KEY);
}
