import { Component, inject, OnInit, signal } from '@angular/core';
import { AdminService } from '../../../../core/services/admin.service';
import { AuthService } from '../../../../core/services/auth.service';
import { NotificationService } from '../../../../shared/notifications/notification.service';
import { isApiError } from '../../../../core/http/api-error';
import { formatDate } from '../../../../shared/utils/dates';
import { AdminAccount, UserRole } from '../../../../shared/models';

/** Управление ролями аккаунтов. Доступно только администратору. */
@Component({
  selector: 'app-admin-page',
  standalone: true,
  templateUrl: './admin-page.html',
  styleUrl: './admin-page.scss',
})
export class AdminPageComponent implements OnInit {
  private readonly admin = inject(AdminService);
  private readonly auth = inject(AuthService);
  private readonly notifications = inject(NotificationService);

  protected readonly accounts = signal<AdminAccount[]>([]);
  protected readonly loading = signal(false);
  protected readonly busyId = signal<string | null>(null);
  protected readonly page = signal(1);
  protected readonly totalPages = signal(1);
  protected readonly totalCount = signal(0);

  ngOnInit(): void {
    void this.load(1);
  }

  protected async load(page: number): Promise<void> {
    this.loading.set(true);
    try {
      const result = await this.admin.list(page, 20);
      this.accounts.set(result.items);
      this.page.set(result.page);
      this.totalPages.set(Math.max(result.totalPages, 1));
      this.totalCount.set(result.totalCount);
    } catch (error) {
      const message = isApiError(error) ? error.message : 'Не удалось загрузить аккаунты';
      this.notifications.error(message);
    } finally {
      this.loading.set(false);
    }
  }

  protected isSelf(account: AdminAccount): boolean {
    return account.id === this.auth.currentUser()?.id;
  }

  protected roleLabel(role: UserRole): string {
    return role === 'admin' ? 'Администратор' : 'Пользователь';
  }

  protected createdOn(account: AdminAccount): string {
    return formatDate(account.createdAt);
  }

  protected async setRole(account: AdminAccount, role: UserRole): Promise<void> {
    if (account.role === role) {
      return;
    }

    this.busyId.set(account.id);
    try {
      const updated = await this.admin.changeRole(account.id, role);
      this.accounts.update((list) =>
        list.map((item) => (item.id === updated.id ? updated : item)),
      );
      this.notifications.success(
        `Роль ${updated.email} изменена на «${this.roleLabel(updated.role)}».`,
      );
    } catch (error) {
      const message = isApiError(error) ? error.message : 'Не удалось изменить роль';
      this.notifications.error(message);
    } finally {
      this.busyId.set(null);
    }
  }

  protected async previous(): Promise<void> {
    if (this.page() > 1) {
      await this.load(this.page() - 1);
    }
  }

  protected async next(): Promise<void> {
    if (this.page() < this.totalPages()) {
      await this.load(this.page() + 1);
    }
  }
}
