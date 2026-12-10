import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AUTH_ERROR_CODES } from '../../../core/auth/auth-error-codes';
import { AuthSession } from '../../../core/auth/auth-session.service';

/** Redirect target of the identity provider: completes the login and goes on to the page the user asked for. */
@Component({
  selector: 'app-callback',
  templateUrl: './callback.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CallbackComponent implements OnInit {
  private readonly session = inject(AuthSession);
  private readonly router = inject(Router);

  async ngOnInit(): Promise<void> {
    try {
      await this.router.navigateByUrl(await this.session.completeLogin(), { replaceUrl: true });
    } catch (err) {
      console.error('The login callback failed', err);
      await this.router.navigate(['/error'], { queryParams: { code: AUTH_ERROR_CODES.loginFailed }, replaceUrl: true });
    }
  }
}
