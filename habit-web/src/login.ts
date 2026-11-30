import { ChangeDetectionStrategy, Component, ElementRef, afterRenderEffect, inject, signal, viewChild } from '@angular/core';
import { ApiError, call, messageOf } from './api';
import { Store } from './store';

@Component({
  selector: 'app-login',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ficha" aria-labelledby="login-title">
      <h1 id="login-title" class="rule">Ingresar</h1>
      <form class="search" (submit)="$event.preventDefault(); submit(user.value, password.value, code.value)">
        <label class="field">Usuario
          <input #user type="text" autocomplete="username" autocapitalize="none" spellcheck="false" maxlength="32" required>
        </label>
        <label class="field">Contraseña
          <input #password type="password" autocomplete="current-password" maxlength="128" required>
        </label>
        <div class="field" [hidden]="!needsCode()">
          <label for="login-code">Código de tu app de autenticación</label>
          <span id="login-code-help" class="hint">Seis dígitos. Si perdiste el celular, usá un código de recuperación.</span>
          <input #code id="login-code" aria-describedby="login-code-help" type="text" autocomplete="one-time-code" autocapitalize="none" spellcheck="false" maxlength="16" [required]="needsCode()">
        </div>
        @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
        <button type="submit" class="primary" [disabled]="busy()">Ingresar</button>
      </form>
    </section>
  `,
})
export class Login {
  private readonly store = inject(Store);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly needsCode = signal(false);
  private readonly code = viewChild.required<ElementRef<HTMLInputElement>>('code');

  constructor() {
    afterRenderEffect(() => {
      if (this.needsCode()) this.code().nativeElement.focus();
    });
  }

  protected async submit(username: string, password: string, code: string) {
    this.busy.set(true);
    this.error.set('');
    try {
      await call('POST', '/api/auth/login', { username, password, code: code || null });
      await this.store.start();
      this.store.go('today');
    } catch (error) {
      if (error instanceof ApiError && error.requires === 'code') this.needsCode.set(true);
      else this.error.set(messageOf(error));
    }
    this.busy.set(false);
  }
}
