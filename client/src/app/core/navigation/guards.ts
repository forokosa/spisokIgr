import { inject } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { UserRole } from '../../shared/models';
import { AuthService } from '../services/auth.service';

/** Домашняя страница по роли (куда вести после входа и со страницы 403). */
export const ROLE_HOME: Record<UserRole, string> = {
  user: '/dashboard',
  admin: '/dashboard',
};

function toLogin(router: Router, redirect?: string): UrlTree {
  return router.createUrlTree(['/login'], {
    queryParams: redirect && redirect !== '/' ? { redirect } : undefined,
  });
}

/** Только для вошедших; гостя — на /login с возвратом после входа. */
export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  return auth.isAuthenticated() ? true : toLogin(inject(Router), state.url);
};

/** Только для указанных ролей: гость — на /login, чужая роль — на страницу 403. */
export function roleGuard(...roles: UserRole[]): CanActivateFn {
  return (_route, state) => {
    const auth = inject(AuthService);
    const router = inject(Router);
    const me = auth.currentUser();
    if (me === null) {
      return toLogin(router, state.url);
    }
    return roles.includes(me.role) ? true : router.parseUrl('/403');
  };
}

/** Только для гостей (вход, регистрация): вошедшего — на домашнюю страницу роли. */
export const guestGuard: CanActivateFn = () => {
  const me = inject(AuthService).currentUser();
  return me === null ? true : inject(Router).parseUrl(ROLE_HOME[me.role]);
};

/** Корень «/»: вошедшего — домой по роли, гостя — на /login. */
export const homeGuard: CanActivateFn = () => {
  const router = inject(Router);
  const me = inject(AuthService).currentUser();
  return me === null ? toLogin(router) : router.parseUrl(ROLE_HOME[me.role]);
};
