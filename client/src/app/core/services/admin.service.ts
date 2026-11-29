import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { catchError, firstValueFrom, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { toApiError } from '../http/api-error';
import { AdminAccount, PagedResult, UserRole } from '../../shared/models';

/** Административные операции над аккаунтами. */
@Injectable({ providedIn: 'root' })
export class AdminService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiUrl}/admin`;

  async list(page = 1, pageSize = 20): Promise<PagedResult<AdminAccount>> {
    const params = new HttpParams()
      .set('page', page)
      .set('pageSize', pageSize);

    return firstValueFrom(
      this.http
        .get<PagedResult<AdminAccount>>(`${this.baseUrl}/accounts`, {
          params,
          withCredentials: true,
        })
        .pipe(catchError((error: unknown) => throwError(() => toApiError(error)))),
    );
  }

  async changeRole(id: string, role: UserRole): Promise<AdminAccount> {
    return firstValueFrom(
      this.http
        .patch<AdminAccount>(
          `${this.baseUrl}/accounts/${id}/role`,
          { role },
          { withCredentials: true },
        )
        .pipe(catchError((error: unknown) => throwError(() => toApiError(error)))),
    );
  }
}
