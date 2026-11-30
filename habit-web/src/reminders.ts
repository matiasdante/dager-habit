import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { SwPush } from '@angular/service-worker';
import { firstValueFrom } from 'rxjs';
import { call } from './api';
import { FieldFeedback, FormFeedback, FormNotice } from './form-feedback';
import { Store } from './store';

@Component({
  selector: 'app-reminders',
  imports: [FieldFeedback, FormNotice],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h3>Recordatorios</h3>
    @if (!secure) {
      <p class="hint">Los avisos necesitan una conexión segura (HTTPS). Publicá la app detrás de un servidor web o proxy inverso con un certificado que tu navegador acepte, o entrá por una VPN que lo ofrezca. Un certificado autofirmado no alcanza en la mayoría de los celulares.</p>
    } @else if (!push.isEnabled) {
      <p class="hint">Este navegador no ofrece avisos, o estás en la versión de desarrollo. Instalá la app desde el navegador para recibirlos.</p>
    } @else if (active()) {
      <p>Te avisamos todos los días a las <strong class="mono">{{ store.me()?.reminderTime }}</strong>, solo si hay algo para hacer.</p>
      <div class="pair">
        <button type="button" class="secondary" (click)="test()" [disabled]="busy()">Probar aviso</button>
        <button type="button" class="secondary" (click)="turnOff()" [disabled]="busy()">Desactivar</button>
      </div>
    } @else {
      <p class="hint">Un aviso por día, a la hora que elijas, solo si tenés repasos o un libro para leer.</p>
      <form class="search" (submit)="$event.preventDefault(); turnOn(time)">
        <div class="field small">
          <label for="reminder-time">Hora del aviso</label>
          <input #time id="reminder-time" name="time" type="time" [value]="store.me()?.reminderTime ?? '20:00'" [fieldFeedback]="feedback" required>
          @if (feedback.fields()['time']; as error) { <span id="reminder-time-error" class="field-error">{{ error }}</span> }
        </div>
        <button type="submit" class="secondary" [disabled]="busy()">Activar avisos</button>
      </form>
    }
    <app-form-notice [feedback]="feedback" />
  `,
})
export class Reminders {
  protected readonly store = inject(Store);
  protected readonly push = inject(SwPush);
  protected readonly secure = isSecureContext && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
  protected readonly feedback = new FormFeedback();
  protected readonly busy = signal(false);
  protected readonly active = computed(() => !!this.store.me()?.reminderTime && (this.store.me()?.devices ?? 0) > 0);

  private async run(action: () => Promise<string>, field?: HTMLInputElement) {
    if (this.busy()) return;
    this.busy.set(true);
    this.feedback.clear();
    try {
      this.feedback.success(await action());
      await this.store.refresh();
    } catch (error) {
      if (error instanceof DOMException) this.feedback.notice.set({ text: 'No pudimos activar los avisos. Revisá los permisos del sitio.', error: true });
      else this.feedback.report(error, field);
    } finally { this.busy.set(false); }
  }

  protected turnOn(input: HTMLInputElement) {
    const time = input.value;
    return this.run(async () => {
      const { publicKey } = await call<{ publicKey: string }>('GET', '/api/push/key');
      const subscription = (await this.push.requestSubscription({ serverPublicKey: publicKey })).toJSON();
      await call('POST', '/api/push/subscribe', { endpoint: subscription.endpoint, keys: subscription.keys });
      await call('PUT', '/api/me/reminder', { time });
      return `Listo: te avisamos a las ${time}.`;
    }, input);
  }

  protected turnOff() {
    return this.run(async () => {
      const current = await firstValueFrom(this.push.subscription);
      if (current) await call('POST', '/api/push/unsubscribe', { endpoint: current.endpoint });
      await this.push.unsubscribe().catch(() => undefined);
      await call('PUT', '/api/me/reminder', { time: null });
      return 'Avisos desactivados.';
    });
  }

  protected test() {
    return this.run(async () => (await call<{ sent: number }>('POST', '/api/push/test')).sent > 0
      ? 'Te mandé un aviso de prueba.' : 'No pude entregar el aviso. Probá desactivar y activar de nuevo.');
  }
}
