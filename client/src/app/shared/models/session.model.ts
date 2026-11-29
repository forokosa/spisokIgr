/** Роль учётной записи (совпадает со значениями API). */
export type UserRole = 'user' | 'admin';

/**
 * Текущий пользователь — ответ POST /auth/login, POST /auth/register и GET /auth/me.
 * Токены в ответ не входят: они живут только в HttpOnly-cookie.
 */
export interface MeDto {
  id: string;
  login: string;
  fullName: string;
  email: string;
  role: UserRole;
}

/** Поля формы входа. */
export interface LoginParams {
  login: string;
  password: string;
}

/** Поля формы регистрации. Роли нет: клиент не может её выбрать. */
export interface RegisterParams {
  fullName: string;
  login: string;
  email: string;
  password: string;
  repeatPassword: string;
}

/** Аккаунт в административном списке. */
export interface AdminAccount {
  id: string;
  login: string;
  name: string;
  email: string;
  role: UserRole;
  createdAt: string;
}
