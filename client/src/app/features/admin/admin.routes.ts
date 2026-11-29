import { Routes } from '@angular/router';

export const ADMIN_ROUTES: Routes = [
  {
    path: '',
    title: 'Администрирование — GameTrack',
    loadComponent: () =>
      import('./pages/admin-page/admin-page').then((m) => m.AdminPageComponent),
  },
];
