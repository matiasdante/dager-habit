import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { call } from './api';
import { FieldFeedback, FormFeedback, FormNotice } from './form-feedback';
import { Store } from './store';

interface Setup { secret: string; uri: string }

@Component({
  selector: 'app-access',
  imports: [FieldFeedback, FormNotice],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ficha settings-card">
      <h3>Sesión</h3>
      <p>Entraste como <strong class="mono">{{ auth()?.username }}</strong>.</p>
      @if (!auth()?.https) {
        <p class="note">Para usar la app fuera de este equipo, conectate por HTTPS para proteger tu contraseña.</p>
      }
      <button type="button" class="secondary" (click)="logout()" [disabled]="busy()">Cerrar sesión</button>
      <app-form-notice [feedback]="sessionFeedback" />
    </section>

    <section class="ficha settings-card">
      <h3>Cambiar la contraseña</h3>
      <form #passwordForm class="search" (submit)="$event.preventDefault(); changePassword(passwordForm, current.value, next.value)">
        <div class="field">
          <label for="account-current">Contraseña actual</label>
          <input #current id="account-current" name="current" type="password" autocomplete="current-password" [fieldFeedback]="passwordFeedback" required>
          @if (passwordFeedback.fields()['current']; as error) { <span class="field-error" id="account-current-error">{{ error }}</span> }
        </div>
        <div class="field">
          <label for="account-next">Contraseña nueva</label>
          <input #next id="account-next" name="next" type="password" autocomplete="new-password" minlength="10" maxlength="128" [fieldFeedback]="passwordFeedback" required>
          @if (passwordFeedback.fields()['next']; as error) { <span class="field-error" id="account-next-error">{{ error }}</span> }
        </div>
        <button type="submit" class="secondary" [disabled]="busy()">Cambiar</button>
        <app-form-notice [feedback]="passwordFeedback" />
      </form>
    </section>

    <section class="ficha settings-card">
      <h3>Segundo factor</h3>
      @if (recovery().length) {
        <div class="note" role="status">
          <p><strong>Guardá estos códigos de recuperación.</strong> Cada uno sirve una sola vez y no vuelven a mostrarse.</p>
          <p class="mono codes">{{ recovery().join('  ') }}</p>
          <button type="button" class="link" (click)="recovery.set([])">Ya los guardé</button>
        </div>
      } @else if (auth()?.totpEnabled) {
        <p class="hint">Al ingresar te pedimos un código de tu app de autenticación.</p>
        <form #disableForm class="search" (submit)="$event.preventDefault(); removeFactor(disableForm, factorPass.value, factorCode.value)">
          <div class="field">
            <label for="factor-password">Contraseña</label>
            <input #factorPass id="factor-password" name="password" type="password" autocomplete="current-password" [fieldFeedback]="factorFeedback" required>
            @if (factorFeedback.fields()['password']; as error) { <span class="field-error" id="factor-password-error">{{ error }}</span> }
          </div>
          <div class="field">
            <label for="factor-recovery">Código de la app o de recuperación</label>
            <input #factorCode id="factor-recovery" name="code" type="text" autocomplete="off" autocapitalize="none" spellcheck="false" maxlength="16" [fieldFeedback]="factorFeedback" required>
            @if (factorFeedback.fields()['code']; as error) { <span class="field-error" id="factor-recovery-error">{{ error }}</span> }
          </div>
          <button type="submit" class="secondary" [disabled]="busy()">Quitar el segundo factor</button>
        </form>
      } @else if (setup(); as pending) {
        <p class="hint">En tu app de autenticación elegí «Agregar cuenta» e ingresá esta clave:</p>
        <p class="mono codes" aria-label="Clave del segundo factor">{{ grouped(pending.secret) }}</p>
        <a class="link" [href]="pending.uri">Abrir en mi app de autenticación</a>
        <form #factorForm class="search" (submit)="$event.preventDefault(); confirmFactor(factorForm, otp.value)">
          <div class="field">
            <label for="factor-otp">Código de seis dígitos</label>
            <input #otp id="factor-otp" name="code" type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6" [fieldFeedback]="factorFeedback" required>
            @if (factorFeedback.fields()['code']; as error) { <span class="field-error" id="factor-otp-error">{{ error }}</span> }
          </div>
          <button type="submit" class="primary" [disabled]="busy()">Confirmar</button>
        </form>
      } @else {
        <p class="hint">Agregá un código de tu app de autenticación al ingreso con contraseña.</p>
        <button type="button" class="secondary" (click)="startFactor()" [disabled]="busy()">Activar el segundo factor</button>
      }
      <app-form-notice [feedback]="factorFeedback" />
    </section>

    @if (auth()?.isAdmin) {
      <section class="ficha settings-card">
        <h3>Personas</h3>
        <ul class="plain">
          @for (person of people(); track person.id) { <li><span class="mono">{{ person.username }}</span>{{ person.isAdmin ? ' (administración)' : '' }}</li> }
        </ul>
        <form #personForm class="search" (submit)="$event.preventDefault(); addPerson(personForm, newUser.value, newPass.value, adminPass.value)">
          <div class="field">
            <label for="person-username">Usuario nuevo</label>
            <input #newUser id="person-username" name="username" autocapitalize="none" autocomplete="off" spellcheck="false" maxlength="32" [fieldFeedback]="personFeedback" required>
            @if (personFeedback.fields()['username']; as error) { <span class="field-error" id="person-username-error">{{ error }}</span> }
          </div>
          <div class="field">
            <label for="person-password">Contraseña inicial</label>
            <input #newPass id="person-password" name="password" type="password" autocomplete="new-password" minlength="10" maxlength="128" [fieldFeedback]="personFeedback" required>
            @if (personFeedback.fields()['password']; as error) { <span class="field-error" id="person-password-error">{{ error }}</span> }
          </div>
          <div class="field">
            <label for="person-admin-password">Tu contraseña de administración</label>
            <input #adminPass id="person-admin-password" name="adminPassword" type="password" autocomplete="current-password" maxlength="128" [fieldFeedback]="personFeedback" required>
            @if (personFeedback.fields()['adminPassword']; as error) { <span class="field-error" id="person-admin-password-error">{{ error }}</span> }
          </div>
          <button type="submit" class="secondary" [disabled]="busy()">Crear persona</button>
          <app-form-notice [feedback]="personFeedback" />
        </form>
      </section>
    }
  `,
})
export class Access {
  private readonly store = inject(Store);
  protected readonly auth = this.store.auth;
  protected readonly sessionFeedback = new FormFeedback();
  protected readonly passwordFeedback = new FormFeedback();
  protected readonly factorFeedback = new FormFeedback();
  protected readonly personFeedback = new FormFeedback();
  protected readonly setup = signal<Setup | null>(null);
  protected readonly recovery = signal<string[]>([]);
  protected readonly people = signal<{ id: number; username: string; isAdmin: boolean }[]>([]);
  protected readonly busy = signal(false);
  protected readonly grouped = (secret: string) => secret.match(/.{1,4}/g)?.join(' ') ?? secret;

  constructor() { void this.loadPeople(); }

  private async loadPeople() {
    if (this.auth()?.isAdmin) {
      this.people.set(await call<{ id: number; username: string; isAdmin: boolean }[]>('GET', '/api/users').catch(() => []));
    }
  }

  private async run(feedback: FormFeedback, action: () => Promise<unknown>, ok?: string, form?: HTMLFormElement) {
    if (this.busy()) return false;
    this.busy.set(true);
    feedback.clear();
    try {
      await action();
      if (ok) feedback.success(ok);
      return true;
    } catch (error) {
      feedback.report(error, form);
      return false;
    } finally { this.busy.set(false); }
  }

  private async reloadAuth() { this.store.auth.set(await call('GET', '/api/auth')); }

  protected logout() {
    return this.run(this.sessionFeedback, async () => {
      await call('POST', '/api/auth/logout');
      await this.store.start();
    });
  }

  protected async changePassword(form: HTMLFormElement, current: string, next: string) {
    if (await this.run(this.passwordFeedback, () => call('POST', '/api/auth/password', { current, next }), 'Cambié tu contraseña.', form)) {
      form.reset();
    }
  }

  protected startFactor() {
    return this.run(this.factorFeedback, async () => this.setup.set(await call<Setup>('POST', '/api/auth/totp/setup')));
  }

  protected confirmFactor(form: HTMLFormElement, code: string) {
    return this.run(this.factorFeedback, async () => {
      this.recovery.set((await call<{ recoveryCodes: string[] }>('POST', '/api/auth/totp/confirm', { code })).recoveryCodes);
      this.setup.set(null);
      await this.reloadAuth();
    }, 'Segundo factor activado.', form);
  }

  protected removeFactor(form: HTMLFormElement, password: string, code: string) {
    return this.run(this.factorFeedback, async () => {
      await call('POST', '/api/auth/totp/disable', { password, code });
      await this.reloadAuth();
    }, 'Quité el segundo factor.', form);
  }

  protected async addPerson(form: HTMLFormElement, username: string, password: string, adminPassword: string) {
    if (await this.run(this.personFeedback, () => call('POST', '/api/users', { username, password, adminPassword }), 'Creé la persona.', form)) {
      form.reset();
      await this.loadPeople();
    }
  }
}
