import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { SwPush } from '@angular/service-worker';
import { firstValueFrom } from 'rxjs';
import { call, messageOf } from './api';
import { Store } from './store';

@Component({
  selector: 'app-reminders',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 class="label">Recordatorios</h2>
    @if (message()) { <p [class]="failed() ? 'error' : 'note'" [attr.role]="failed() ? 'alert' : 'status'">{{ message() }}</p> }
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
      <p class="hint">Un aviso por día, a la hora que elijas, solo si tenés repasos o un libro para leer. Sin culpas.</p>
      <label class="field small">Hora del aviso <input #time type="time" [value]="store.me()?.reminderTime ?? '20:00'" required></label>
      <button type="button" class="secondary" (click)="turnOn(time.value)" [disabled]="busy()">Activar avisos</button>
    }
  `,
})
export class Reminders {
  protected readonly store = inject(Store);
  protected readonly push = inject(SwPush);
  protected readonly secure = isSecureContext && 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
  protected readonly message = signal('');
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);
  protected readonly active = computed(() => !!this.store.me()?.reminderTime && (this.store.me()?.devices ?? 0) > 0);

  private async run(action: () => Promise<string>) {
    this.busy.set(true);
    try {
      this.message.set(await action());
      this.failed.set(false);
      await this.store.refresh();
    } catch (error) {
      this.message.set(error instanceof DOMException ? 'No pudimos activar los avisos. Revisá que el navegador los permita para este sitio.' : messageOf(error));
      this.failed.set(true);
    }
    this.busy.set(false);
  }

  protected turnOn(time: string) {
    return this.run(async () => {
      const { publicKey } = await call<{ publicKey: string }>('GET', '/api/push/key');
      const subscription = (await this.push.requestSubscription({ serverPublicKey: publicKey })).toJSON();
      await call('POST', '/api/push/subscribe', { endpoint: subscription.endpoint, keys: subscription.keys });
      await call('PUT', '/api/me/reminder', { time });
      return `Listo: te avisamos a las ${time}.`;
    });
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
