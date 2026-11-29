import { Routes } from '@angular/router';

/** Гостевые экраны: вход и регистрация (восстановление пароля в лабе не требуется). */
export const AUTH_ROUTES: Routes = [
  {
    path: 'login',
    title: 'Вход — GameTrack',
    loadComponent: () => import('./pages/login-page/login-page').then((m) => m.LoginPageComponent),
  },
  {
    path: 'register',
    title: 'Регистрация — GameTrack',
    loadComponent: () =>
      import('./pages/register-page/register-page').then((m) => m.RegisterPageComponent),
  },
];
