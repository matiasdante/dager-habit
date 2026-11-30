import { ChangeDetectionStrategy, Component, ElementRef, afterRenderEffect, computed, inject, output, signal, viewChild } from '@angular/core';
import { ApiError, call, messageOf } from './api';
import { Store } from './store';

@Component({
  selector: 'app-login',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ficha" aria-labelledby="login-title">
      @if (choosingPassword()) {
        <h1 #setupTitle id="login-title" class="rule" tabindex="-1">Elegí la contraseña de admin</h1>
        <form class="search" (submit)="$event.preventDefault(); setPassword(next.value, repeat.value)">
          <input type="hidden" name="username" value="admin" autocomplete="username">
          <label class="field">Contraseña nueva (10 caracteres o más)
            <input #next name="password" type="password" autocomplete="new-password" minlength="10" maxlength="128" required>
          </label>
          <label class="field">Repetí la contraseña nueva
            <input #repeat type="password" autocomplete="new-password" minlength="10" maxlength="128" required>
          </label>
          @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
          <button type="submit" class="primary" [disabled]="busy()">Guardar contraseña e ingresar</button>
        </form>
      } @else {
        <h1 id="login-title" class="rule">Ingresar</h1>
        @if (store.auth()?.setupRequired) {
          @if (localSetup()) {
            <p class="hint">Primer ingreso: usá <strong>admin</strong>, dejá la contraseña vacía y elegí una a continuación.</p>
          } @else {
            <p class="note">Desde el equipo que aloja la app, abrí su dirección local y configurá la contraseña de admin.</p>
          }
        }
        <form class="search" (submit)="$event.preventDefault(); submit(user.value, password.value, code.value)">
          <label class="field">Usuario
            <input #user name="username" type="text" autocomplete="username" autocapitalize="none" spellcheck="false"
              maxlength="32" [value]="localSetup() ? 'admin' : ''" (input)="needsCode.set(false)" required>
          </label>
          <label class="field">Contraseña
            <input #password name="password" type="password" autocomplete="current-password" maxlength="128" [required]="!localSetup()">
          </label>
          <div class="field" [hidden]="!needsCode()">
            <label for="login-code">Código de tu app de autenticación</label>
            <span id="login-code-help" class="hint">Seis dígitos. Si perdiste el celular, usá un código de recuperación.</span>
            <input #code id="login-code" aria-describedby="login-code-help" type="text" autocomplete="one-time-code"
              autocapitalize="none" spellcheck="false" maxlength="16" [required]="needsCode()">
          </div>
          @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
          <button type="submit" class="primary" [disabled]="busy()">Ingresar</button>
        </form>
      }
    </section>
  `,
})
export class Login {
  readonly authenticated = output<void>();
  protected readonly store = inject(Store);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly needsCode = signal(false);
  protected readonly choosingPassword = signal(false);
  protected readonly localSetup = computed(() => this.store.auth()?.setupRequired && this.store.auth()?.localSetup);
  private readonly setupTitle = viewChild<ElementRef<HTMLElement>>('setupTitle');
  private readonly code = viewChild<ElementRef<HTMLInputElement>>('code');

  constructor() {
    afterRenderEffect(() => {
      if (this.choosingPassword()) this.setupTitle()?.nativeElement.focus();
      else if (this.needsCode()) this.code()?.nativeElement.focus();
    });
  }

  protected async submit(username: string, password: string, code: string) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await call<{ requires: 'password' } | undefined>('POST', '/api/auth/login', { username, password, code: code || null });
      if (result?.requires === 'password') this.choosingPassword.set(true);
      else this.authenticated.emit();
    } catch (error) {
      if (error instanceof ApiError && error.requires === 'code') this.needsCode.set(true);
      else this.error.set(messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async setPassword(password: string, confirmation: string) {
    if (this.busy()) return;
    if (password !== confirmation) {
      this.error.set('Las contraseñas no coinciden.');
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      await call('POST', '/api/auth/bootstrap', { password });
      this.authenticated.emit();
    } catch (error) {
      if (error instanceof ApiError && (error.status === 401 || error.status === 409)) {
        this.choosingPassword.set(false);
        this.error.set('Volvé a ingresar para continuar.');
      } else this.error.set(messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }
}
