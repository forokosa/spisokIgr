import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ROLE_HOME } from '../../../../core/navigation/guards';
import { AuthService } from '../../../../core/services/auth.service';
import { GamesService } from '../../../../core/services/games.service';
import { ProfileService } from '../../../../core/services/profile.service';
import { StatisticsService } from '../../../../core/services/statistics.service';
import { NotificationService } from '../../../../shared/notifications/notification.service';
import { errorTextFor } from '../../../../shared/validators/error-texts';
import {
  loginCharsetValidator,
  passwordStrengthValidator,
  passwordsMatchValidator,
  requiredTrimValidator,
} from '../../../../shared/validators/validators';
import { isApiError } from '../../../../core/http/api-error';
import { RegisterParams } from '../../../../shared/models';

type RegisterField = keyof RegisterParams;

/**
 * Регистрация (по эталону PR #6): ФИО, логин, email, пароль и повтор.
 * Правила полей совпадают с серверными; роль не выбирается — сервер всегда
 * создаёт «user». Ошибки сервера (400 по полям, 409 занятый логин/email,
 * 429 лимит попыток) показываются у полей и уведомлением.
 */
@Component({
  selector: 'app-register-page',
  standalone: true,
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './register-page.html',
  styleUrl: './register-page.scss',
})
export class RegisterPageComponent {
  private readonly fb = inject(FormBuilder);
  private readonly auth = inject(AuthService);
  private readonly games = inject(GamesService);
  private readonly statistics = inject(StatisticsService);
  private readonly profile = inject(ProfileService);
  private readonly router = inject(Router);
  private readonly notifications = inject(NotificationService);

  protected readonly showPassword = signal(false);
  protected readonly showRepeatPassword = signal(false);
  protected readonly submitting = signal(false);

  /** Ошибки полей из ответа сервера 400. */
  private readonly serverErrors = signal<Partial<Record<RegisterField, string>>>({});

  protected readonly form = this.fb.nonNullable.group(
    {
      fullName: this.fb.nonNullable.control('', [
        requiredTrimValidator(),
        Validators.minLength(2),
        Validators.maxLength(100),
      ]),
      login: this.fb.nonNullable.control('', [
        requiredTrimValidator(),
        Validators.minLength(3),
        Validators.maxLength(50),
        loginCharsetValidator(),
      ]),
      email: this.fb.nonNullable.control('', [
        requiredTrimValidator(),
        Validators.email,
        Validators.maxLength(254),
      ]),
      password: this.fb.nonNullable.control('', [
        requiredTrimValidator(),
        Validators.minLength(8),
        Validators.maxLength(128),
        passwordStrengthValidator(),
      ]),
      repeatPassword: this.fb.nonNullable.control('', [requiredTrimValidator()]),
    },
    { validators: passwordsMatchValidator('password', 'repeatPassword') },
  );

  constructor() {
    // Правка поля убирает его серверную ошибку.
    this.form.valueChanges.subscribe(() => {
      if (Object.keys(this.serverErrors()).length > 0) {
        this.serverErrors.set({});
      }
    });
  }

  protected errorOf(field: RegisterField): string | null {
    const control = this.form.controls[field];
    if (!control.touched) {
      return null;
    }
    const own = errorTextFor(control.errors);
    if (own) {
      return own;
    }
    if (field === 'repeatPassword' && this.form.hasError('mismatch')) {
      return 'Пароли не совпадают';
    }
    return this.serverErrors()[field] ?? null;
  }

  protected togglePassword(): void {
    this.showPassword.update((value) => !value);
  }

  protected toggleRepeatPassword(): void {
    this.showRepeatPassword.update((value) => !value);
  }

  protected async submit(): Promise<void> {
    if (this.submitting()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.notifications.error('Данные заполнены неверно');
      return;
    }

    this.submitting.set(true);
    try {
      const raw = this.form.getRawValue();
      const me = await this.auth.register({
        fullName: raw.fullName.trim(),
        login: raw.login.trim(),
        email: raw.email.trim(),
        password: raw.password,
        repeatPassword: raw.repeatPassword,
      });
      this.resetUserData();
      this.notifications.success(`Аккаунт создан. Добро пожаловать, ${me.fullName}!`);
      await this.router.navigateByUrl(ROLE_HOME[me.role]);
    } catch (error) {
      if (isApiError(error)) {
        this.applyServerErrors(error.status, error.message, error.errors);
        this.notifications.error(error.message);
      } else {
        this.notifications.error('Не удалось создать аккаунт');
      }
    } finally {
      this.submitting.set(false);
    }
  }

  private applyServerErrors(
    status: number,
    message: string,
    errors: Record<string, string[]> | undefined,
  ): void {
    const mapped: Partial<Record<RegisterField, string>> = {};
    for (const [field, texts] of Object.entries(errors ?? {})) {
      if (field in this.form.controls && texts.length > 0) {
        mapped[field as RegisterField] = texts[0];
      }
    }
    // 409: подсвечиваем поле, которое занято.
    if (status === 409) {
      if (message.includes('логином')) {
        mapped.login = message;
      } else if (message.includes('email')) {
        mapped.email = message;
      }
    }
    this.serverErrors.set(mapped);
    this.form.markAllAsTouched();
  }

  private resetUserData(): void {
    this.games.reset();
    this.statistics.reset();
    this.profile.reset();
  }
}
