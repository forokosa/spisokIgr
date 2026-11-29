import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ROLE_HOME } from '../../core/navigation/guards';
import { AuthService } from '../../core/services/auth.service';

/** Страница 403: пользователь вошёл, но его роли раздел недоступен. */
@Component({
  selector: 'app-forbidden-page',
  standalone: true,
  imports: [RouterLink],
  template: `<section class="forbidden">
    <i class="pi pi-lock" aria-hidden="true"></i>
    <h1>Доступ запрещён</h1>
    <p>У вашей роли нет прав на этот раздел. Если это ошибка, обратитесь к администратору.</p>
    <a class="gt-btn gt-btn--primary" [routerLink]="homeRoute()">
      <i class="pi pi-home" aria-hidden="true"></i>На главную
    </a>
  </section>`,
  styles: [
    `
      .forbidden {
        display: flex;
        flex-direction: column;
        align-items: center;
        justify-content: center;
        gap: 12px;
        text-align: center;
        min-height: 70vh;
        padding: 40px 20px;
      }

      .forbidden i {
        font-size: 64px;
        color: var(--gt-accent);
        opacity: 0.85;
      }

      h1 {
        font-size: 24px;
        font-weight: 800;
      }

      p {
        color: var(--gt-text-muted);
        max-width: 380px;
      }

      a {
        margin-top: 12px;
      }
    `,
  ],
})
export class ForbiddenPageComponent {
  private readonly auth = inject(AuthService);

  protected readonly homeRoute = computed(() => {
    const role = this.auth.currentUser()?.role;
    return role ? ROLE_HOME[role] : '/login';
  });
}
