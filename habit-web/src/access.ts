import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { call, messageOf } from './api';
import { Store } from './store';

interface Setup { secret: string; uri: string }

@Component({
  selector: 'app-access',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="label" id="access-title">Acceso</h2>
    @if (message()) { <p [class]="failed() ? 'error' : 'note'" [attr.role]="failed() ? 'alert' : 'status'">{{ message() }}</p> }

    <p>Entraste como <strong class="mono">{{ auth()?.username }}</strong>.</p>
    @if (!auth()?.https) {
      <p class="error" role="note">Estás usando HTTP: tu contraseña viaja sin cifrar. Para usarla fuera de este equipo, publicá la app con HTTPS.</p>
    }
    <button type="button" class="secondary" (click)="logout()">Cerrar sesión</button>

    <h3 class="label">Cambiar la contraseña</h3>
    <form class="search" (submit)="$event.preventDefault(); changePassword(current.value, next.value)">
      <label class="field">Contraseña actual <input #current type="password" autocomplete="current-password" required></label>
      <label class="field">Contraseña nueva <input #next type="password" autocomplete="new-password" minlength="10" maxlength="128" required></label>
      <button type="submit" class="secondary">Cambiar</button>
    </form>

    <h3 class="label">Segundo factor</h3>
    @if (recovery().length) {
      <div class="note" role="status">
        <p><strong>Guardá estos códigos de recuperación.</strong> Cada uno sirve una sola vez y no vuelven a mostrarse.</p>
        <p class="mono codes">{{ recovery().join('  ') }}</p>
        <button type="button" class="link" (click)="recovery.set([])">Ya los guardé</button>
      </div>
    } @else if (auth()?.totpEnabled) {
      <p class="hint">Activado: al ingresar pedimos el código de tu app (Bitwarden, Google Authenticator u otra).</p>
      <form class="search" (submit)="$event.preventDefault(); removeFactor(factorPass.value, factorCode.value)">
        <label class="field">Contraseña <input #factorPass type="password" autocomplete="current-password" required></label>
        <label class="field">Código de la app o de recuperación <input #factorCode type="text" autocomplete="off" autocapitalize="none" maxlength="16" required></label>
        <button type="submit" class="secondary">Quitar el segundo factor</button>
      </form>
    } @else if (setup(); as pending) {
      <p class="hint">En tu app de autenticación elegí "agregar cuenta" e ingresá esta clave a mano:</p>
      <p class="mono codes" aria-label="Clave del segundo factor">{{ grouped(pending.secret) }}</p>
      <a class="link" [href]="pending.uri">Abrir en mi app de autenticación</a>
      <form class="search" (submit)="$event.preventDefault(); confirmFactor(otp.value)">
        <label class="field">Código de seis dígitos <input #otp type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6" required></label>
        <button type="submit" class="primary">Confirmar</button>
      </form>
    } @else {
      <p class="hint">Suma una capa: además de la contraseña, un código que cambia cada 30 segundos.</p>
      <button type="button" class="secondary" (click)="startFactor()">Activar el segundo factor</button>
    }

    @if (auth()?.isAdmin) {
      <h3 class="label">Personas</h3>
      <ul class="plain">
        @for (person of people(); track person.id) { <li><span class="mono">{{ person.username }}</span>{{ person.isAdmin ? ' (administración)' : '' }}</li> }
      </ul>
      <form #personForm class="search" (submit)="$event.preventDefault(); addPerson(personForm, newUser.value, newPass.value, adminPass.value)">
        <label class="field">Usuario nuevo <input #newUser type="text" autocapitalize="none" spellcheck="false" maxlength="32" required></label>
        <label class="field">Contraseña inicial <input #newPass type="password" autocomplete="new-password" minlength="10" maxlength="128" required></label>
        <label class="field">Tu contraseña de administración <input #adminPass type="password" autocomplete="current-password" maxlength="128" required></label>
        <button type="submit" class="secondary" [disabled]="addingPerson()">Crear persona</button>
      </form>
    }
  `,
})
export class Access {
  private readonly store = inject(Store);
  protected readonly auth = this.store.auth;
  protected readonly message = signal('');
  protected readonly failed = signal(false);
  protected readonly setup = signal<Setup | null>(null);
  protected readonly recovery = signal<string[]>([]);
  protected readonly people = signal<{ id: number; username: string; isAdmin: boolean }[]>([]);
  protected readonly addingPerson = signal(false);
  protected readonly grouped = (secret: string) => secret.match(/.{1,4}/g)?.join(' ') ?? secret;

  constructor() { this.loadPeople(); }

  private async loadPeople() {
    if (this.auth()?.isAdmin) {
      this.people.set(await call<{ id: number; username: string; isAdmin: boolean }[]>('GET', '/api/users').catch(() => []));
    }
  }

  private async run(action: () => Promise<unknown>, ok: string) {
    try {
      await action();
      this.message.set(ok);
      this.failed.set(false);
    } catch (error) {
      this.message.set(messageOf(error));
      this.failed.set(true);
      return false;
    }
    return true;
  }

  private async reloadAuth() {
    this.store.auth.set(await call('GET', '/api/auth'));
    await this.loadPeople();
  }

  protected async logout() {
    await call('POST', '/api/auth/logout').catch(() => undefined);
    await this.store.start();
  }

  protected changePassword(current: string, next: string) {
    return this.run(() => call('POST', '/api/auth/password', { current, next }), 'Cambié tu contraseña.');
  }

  protected async startFactor() {
    await this.run(async () => this.setup.set(await call<Setup>('POST', '/api/auth/totp/setup')), 'Ingresá la clave en tu app y confirmá con el código.');
  }

  protected async confirmFactor(code: string) {
    const done = await this.run(async () => {
      this.recovery.set((await call<{ recoveryCodes: string[] }>('POST', '/api/auth/totp/confirm', { code })).recoveryCodes);
      this.setup.set(null);
    }, 'Segundo factor activado.');
    if (done) await this.reloadAuth();
  }

  protected async removeFactor(password: string, code: string) {
    if (await this.run(() => call('POST', '/api/auth/totp/disable', { password, code }), 'Quité el segundo factor.')) await this.reloadAuth();
  }

  protected async addPerson(form: HTMLFormElement, username: string, password: string, adminPassword: string) {
    if (this.addingPerson()) return;
    this.addingPerson.set(true);
    try {
      if (await this.run(() => call('POST', '/api/users', { username, password, adminPassword }), 'Creé la persona.')) {
        form.reset();
        await this.loadPeople();
      }
    } finally {
      this.addingPerson.set(false);
    }
  }
}
