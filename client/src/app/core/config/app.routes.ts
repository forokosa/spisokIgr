import { Routes } from '@angular/router';
import { AUTH_ROUTES } from '../../features/auth/auth.routes';
import { AppShellComponent } from '../../layout/app-shell/app-shell';
import { ForbiddenPageComponent } from '../../layout/forbidden/forbidden-page';
import { GuestShellComponent } from '../../layout/guest-shell/guest-shell';
import { NotFoundPageComponent } from '../../layout/not-found/not-found-page';
import { authGuard, guestGuard, homeGuard, roleGuard } from '../navigation/guards';

/**
 * Маршруты (по эталону PR #6):
 *  - «/» — homeGuard: вошедшего домой по роли, гостя на /login;
 *  - /login, /register — гостевая оболочка, только для гостей (guestGuard);
 *  - остальное — оболочка приложения, только для вошедших (authGuard);
 *    /admin — только роль admin (roleGuard), чужая роль получает /403.
 */
export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [homeGuard], children: [] },
  {
    path: '',
    component: GuestShellComponent,
    canActivate: [guestGuard],
    children: AUTH_ROUTES,
  },
  {
    path: '',
    component: AppShellComponent,
    canActivate: [authGuard],
    children: [
      {
        path: 'dashboard',
        loadChildren: () =>
          import('../../features/dashboard/dashboard.routes').then((m) => m.DASHBOARD_ROUTES),
      },
      {
        path: 'games',
        loadChildren: () => import('../../features/games/games.routes').then((m) => m.GAMES_ROUTES),
      },
      {
        path: 'wishlist',
        loadChildren: () =>
          import('../../features/wishlist/wishlist.routes').then((m) => m.WISHLIST_ROUTES),
      },
      {
        path: 'statistics',
        loadChildren: () =>
          import('../../features/statistics/statistics.routes').then((m) => m.STATISTICS_ROUTES),
      },
      {
        path: 'profile',
        loadChildren: () =>
          import('../../features/profile/profile.routes').then((m) => m.PROFILE_ROUTES),
      },
      {
        path: 'admin',
        canActivate: [roleGuard('admin')],
        loadChildren: () => import('../../features/admin/admin.routes').then((m) => m.ADMIN_ROUTES),
      },
      { path: '403', title: 'Доступ запрещён — GameTrack', component: ForbiddenPageComponent },
      { path: '**', component: NotFoundPageComponent },
    ],
  },
];
