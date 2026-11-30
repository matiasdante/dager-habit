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
    <p class="hint">Te avisamos a la hora que elijas. Los avisos se frenan cuando guardás una lectura o completás un repaso.</p>
    <form #schedule class="search" (submit)="$event.preventDefault(); save(schedule, time.value, repeats(), +interval.value)">
      <div class="pair schedule-fields">
        <div class="field">
          <label for="reminder-time">Hora del aviso</label>
          <input #time id="reminder-time" name="time" type="time" [value]="store.me()?.reminderTime ?? '20:00'" [fieldFeedback]="feedback" required>
          @if (feedback.fields()['time']; as error) { <span id="reminder-time-error" class="field-error">{{ error }}</span> }
        </div>
        <div class="field">
          <label for="reminder-repeats">Repeticiones</label>
          <select #count id="reminder-repeats" name="repeats" [value]="repeats()" (change)="repeats.set(+count.value)" [fieldFeedback]="feedback">
            <option value="0">Ninguna</option><option value="1">Una</option><option value="2">Dos</option>
          </select>
          @if (feedback.fields()['repeats']; as error) { <span id="reminder-repeats-error" class="field-error">{{ error }}</span> }
        </div>
        <div class="field" [hidden]="!repeats()">
          <label for="reminder-interval">Repetir cada</label>
          <select #interval id="reminder-interval" name="interval" [value]="store.me()?.reminderInterval ?? 60" [fieldFeedback]="feedback" [disabled]="!repeats()">
            <option value="30">30 minutos</option><option value="60">1 hora</option><option value="120">2 horas</option>
          </select>
          @if (feedback.fields()['interval']; as error) { <span id="reminder-interval-error" class="field-error">{{ error }}</span> }
        </div>
      </div>
      <div class="pair">
        <button type="submit" class="primary" [disabled]="busy()">{{ active() ? 'Guardar horario' : 'Activar recordatorios' }}</button>
        @if (active()) {
          <button type="button" class="secondary" (click)="turnOff()" [disabled]="busy()">Desactivar recordatorios</button>
        }
      </div>
    </form>
    @if (!available) {
      <p class="hint">En Android, abrí la app desde un navegador compatible con HTTPS e instalala como PWA para recibir los avisos.</p>
    } @else if (active()) {
      <div class="pair">
        <button type="button" class="secondary" (click)="subscribe()" [disabled]="busy()">Recibir en este dispositivo</button>
        @if (store.me()?.devices) {
          <button type="button" class="secondary" (click)="test()" [disabled]="busy()">Enviar aviso de prueba</button>
        }
      </div>
    }
    <app-form-notice [feedback]="feedback" />
  `,
})
export class Reminders {
  protected readonly store = inject(Store);
  protected readonly push = inject(SwPush);
  protected readonly available = this.push.isEnabled && isSecureContext && 'PushManager' in window && 'Notification' in window;
  protected readonly feedback = new FormFeedback();
  protected readonly busy = signal(false);
  protected readonly active = computed(() => !!this.store.me()?.reminderTime);
  protected readonly repeats = signal(this.store.me()?.reminderRepeats ?? 0);

  private async run(action: () => Promise<string>, form?: HTMLFormElement) {
    if (this.busy()) return;
    this.busy.set(true);
    this.feedback.clear();
    try {
      this.feedback.success(await action());
      await this.store.refresh();
    } catch (error) {
      if (error instanceof DOMException) this.feedback.notice.set({ text: 'No pudimos activar los avisos. Revisá los permisos del sitio.', error: true });
      else this.feedback.report(error, form);
    } finally { this.busy.set(false); }
  }

  protected save(form: HTMLFormElement, time: string, repeats: number, interval: number) {
    return this.run(async () => {
      await call('PUT', '/api/me/reminder', { time, repeats, interval: repeats ? interval : null });
      return 'Horario de recordatorios guardado.';
    }, form);
  }

  protected subscribe() {
    return this.run(async () => {
      const { publicKey } = await call<{ publicKey: string }>('GET', '/api/push/key');
      const current = await firstValueFrom(this.push.subscription);
      const subscription = (current ?? await this.push.requestSubscription({ serverPublicKey: publicKey })).toJSON();
      await call('POST', '/api/push/subscribe', { endpoint: subscription.endpoint, keys: subscription.keys });
      return 'Este dispositivo ya puede recibir los avisos.';
    });
  }

  protected turnOff() {
    return this.run(async () => {
      await call('PUT', '/api/me/reminder', { time: null });
      this.repeats.set(0);
      return 'Recordatorios desactivados en todos tus dispositivos.';
    });
  }

  protected test() {
    return this.run(async () => (await call<{ sent: number }>('POST', '/api/push/test')).sent > 0
      ? 'Te mandé un aviso de prueba.' : 'No pude entregar el aviso. Revisá el permiso de notificaciones del navegador.');
  }
}
