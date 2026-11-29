import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ROLE_HOME } from '../../../../core/navigation/guards';
import { AuthService } from '../../../../core/services/auth.service';
import { GamesService } from '../../../../core/services/games.service';
import { ProfileService } from '../../../../core/services/profile.service';
import { StatisticsService } from '../../../../core/services/statistics.service';
import { NotificationService } from '../../../../shared/notifications/notification.service';
import { errorTextFor } from '../../../../shared/validators/error-texts';
import { requiredTrimValidator } from '../../../../shared/validators/validators';
import { isApiError } from '../../../../core/http/api-error';

/**
 * Экран входа по логину и паролю. Пароль уходит на сервер один раз в теле
 * POST /api/auth/login; дальше запросы авторизуются токеном в HttpOnly-cookie.
 */
@Component({
  selector: 'app-login-page',
  standalone: true,
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './login-page.html',
  styleUrl: './login-page.scss',
})
export class LoginPageComponent {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  private readonly games = inject(GamesService);
  private readonly statistics = inject(StatisticsService);
  private readonly profile = inject(ProfileService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly notifications = inject(NotificationService);

  protected readonly showPassword = signal(false);
  protected readonly submitting = signal(false);

  protected readonly form = this.fb.nonNullable.group({
    login: this.fb.nonNullable.control('demo', [requiredTrimValidator(), Validators.maxLength(50)]),
    password: this.fb.nonNullable.control('demo1234', [
      Validators.required,
      Validators.maxLength(128),
    ]),
  });

  protected get loginControl() {
    return this.form.controls.login;
  }

  protected get passwordControl() {
    return this.form.controls.password;
  }

  protected loginError(): string | null {
    return this.loginControl.touched ? errorTextFor(this.loginControl.errors) : null;
  }

  protected passwordError(): string | null {
    return this.passwordControl.touched ? errorTextFor(this.passwordControl.errors) : null;
  }

  protected togglePassword(): void {
    this.showPassword.update((value) => !value);
  }

  protected async submit(): Promise<void> {
    if (this.submitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    try {
      const { login, password } = this.form.getRawValue();
      const me = await this.auth.login({ login: login.trim(), password });
      this.resetUserData();
      this.notifications.success(`Добро пожаловать, ${me.fullName}!`);
      const redirect = this.route.snapshot.queryParamMap.get('redirect');
      const target = redirect && redirect.startsWith('/') && !redirect.startsWith('//')
        ? redirect
        : ROLE_HOME[me.role];
      await this.router.navigateByUrl(target);
    } catch (error) {
      const message = isApiError(error) ? error.message : 'Не удалось выполнить вход';
      this.notifications.error(message);
    } finally {
      this.submitting.set(false);
    }
  }

  /** Убирает данные предыдущего аккаунта из кэшей сервисов. */
  private resetUserData(): void {
    this.games.reset();
    this.statistics.reset();
    this.profile.reset();
  }
}
