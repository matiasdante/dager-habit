import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { call, messageOf } from './api';
import { Access } from './access';
import { Reminders } from './reminders';
import { SoundEffects } from './sound-effects';
import { Store, addDays, shortDay } from './store';

@Component({
  selector: 'app-settings',
  imports: [Access, Reminders],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section id="ajustes" class="ficha" aria-labelledby="settings-title">
      <h1 id="settings-title" class="rule">Ajustes</h1>
      <section class="settings-group" aria-labelledby="pause-title">
        <h2 class="label" id="pause-title">Pausa</h2>
        <p class="hint">Elegí los días de pausa. Durante ese tiempo, la planta queda como está.</p>
        @if (store.pauses().length) {
          <ul class="plain">
            @for (pause of store.pauses(); track pause.id) {
              <li><span class="mono">{{ day(pause.from) }} al {{ day(pause.to) }}</span>
                <button type="button" class="link" [attr.aria-label]="'Quitar pausa del ' + day(pause.from) + ' al ' + day(pause.to)"
                  (click)="removePause(pause.id)">Quitar</button></li>
            }
          </ul>
        }
        <form class="search" (submit)="$event.preventDefault(); addPause(from.value, to.value)">
          <div class="pair dates">
            <label class="field small">Desde <input #from type="date" [value]="today()" [min]="today()" required></label>
            <label class="field small">Hasta <input #to type="date" [value]="defaultEnd()" [min]="today()" required></label>
          </div>
          <button type="submit" class="secondary">Pausar esos días</button>
        </form>
        @if (notice()?.area === 'pause') { <p [class]="failed() ? 'error' : 'note'" [attr.role]="failed() ? 'alert' : 'status'">{{ notice()?.text }}</p> }
      </section>

      <section class="settings-group" aria-labelledby="lives-title">
        <h2 class="label" id="lives-title">Tus plantas</h2>
        <ul class="lives">
          @for (life of lives(); track life.number) {
            <li class="mini">
              <span class="mono">Vida {{ life.number }}, {{ life.fulfilledDays }} {{ life.fulfilledDays === 1 ? 'día' : 'días' }} de crecimiento</span>
              <span>{{ life.diedOn ? day(life.plantedOn) + ' al ' + day(life.diedOn) : 'Desde el ' + day(life.plantedOn) + ', en curso' }}</span>
            </li>
          } @empty {
            <li class="empty">Tu primera planta aparece cuando hagas tu primer repaso o volcado.</li>
          }
        </ul>
      </section>

      <app-reminders class="settings-group" />

      <section class="settings-group" aria-labelledby="sound-title">
        <h2 class="label" id="sound-title">Sonido</h2>
        <label class="sound-option">
          <input type="checkbox" [checked]="sounds.enabled()" (change)="sounds.setEnabled($any($event.target).checked)">
          Efectos de sello y riego
        </label>
      </section>

      <section class="settings-group" aria-labelledby="zone-title">
        <h2 class="label" id="zone-title">Zona horaria</h2>
        <p>Cada día cierra a medianoche en <strong class="mono">{{ store.me()?.timeZone }}</strong>.</p>
        @if (device() !== store.me()?.timeZone) {
          <button type="button" class="secondary" (click)="useDevice()">Usar la de este dispositivo ({{ device() }})</button>
        }
        @if (notice()?.area === 'zone') { <p [class]="failed() ? 'error' : 'note'" [attr.role]="failed() ? 'alert' : 'status'">{{ notice()?.text }}</p> }
      </section>

      <app-access class="settings-group" />

      <section class="settings-group" aria-labelledby="backup-title">
        <h2 class="label" id="backup-title">Respaldo de la versión anterior</h2>
        <p class="hint" id="backup-help">Importá el respaldo (.json) para recuperar tus libros y sesiones cerradas. Los repasos se reprograman para los próximos días.</p>
        <label class="field">Archivo de respaldo
          <input type="file" accept="application/json,.json" aria-describedby="backup-help" (change)="importFile($event)">
        </label>
        @if (notice()?.area === 'backup') { <p [class]="failed() ? 'error' : 'note'" [attr.role]="failed() ? 'alert' : 'status'">{{ notice()?.text }}</p> }
      </section>

      <section class="settings-group" aria-labelledby="data-title">
        <h2 class="label" id="data-title">Tus datos</h2>
        <p class="hint">Tus lecturas se guardan en tu servidor. Las búsquedas de libros consultan un catálogo externo y, si activás los recordatorios, tu navegador recibe avisos cifrados.</p>
      </section>
    </section>
  `,
})
export class Settings {
  protected readonly store = inject(Store);
  protected readonly sounds = inject(SoundEffects);
  protected readonly notice = signal<{ area: 'pause' | 'zone' | 'backup'; text: string; failed: boolean } | null>(null);
  protected readonly failed = computed(() => this.notice()?.failed ?? false);
  protected readonly device = signal(Intl.DateTimeFormat().resolvedOptions().timeZone);
  protected readonly today = computed(() => this.store.reviews()?.today ?? new Date().toISOString().slice(0, 10));
  protected readonly defaultEnd = computed(() => addDays(this.today(), 6));
  protected readonly lives = computed(() => (this.store.plant()?.lives ?? [])
    .map((life, index) => ({ ...life, number: index + 1 })).reverse());

  protected day(value: string) { return shortDay(value); }

  private async run(area: 'pause' | 'zone', action: () => Promise<unknown>, ok: string) {
    try {
      await action();
      this.notice.set({ area, text: ok, failed: false });
      await this.store.refresh();
    } catch (error) {
      this.notice.set({ area, text: messageOf(error), failed: true });
    }
  }

  protected async importFile(event: Event) {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (file.size > 5_000_000) { this.backupNotice('El archivo pesa más de 5 MB.', true); return; }
    let backup: unknown;
    try { backup = JSON.parse(await file.text()); }
    catch { this.backupNotice('Ese archivo no es un respaldo válido.', true); return; }
    try {
      const result = await call<{ books: number; sessions: number }>('POST', '/api/import', backup);
      const books = result.books === 1 ? '1 libro' : `${result.books} libros`;
      const sessions = result.sessions === 1 ? '1 sesión' : `${result.sessions} sesiones`;
      this.backupNotice(`Importé ${books} y ${sessions}. Tus repasos vuelven a empezar en los próximos días.`);
      await this.store.refresh();
    } catch (error) {
      this.backupNotice(messageOf(error), true);
    }
  }

  private backupNotice(text: string, failed = false) { this.notice.set({ area: 'backup', text, failed }); }

  protected useDevice() {
    return this.run('zone', () => call('PUT', '/api/me/time-zone', { timeZone: this.device() }), 'Listo, usamos la zona de este dispositivo.');
  }

  protected addPause(from: string, to: string) {
    return this.run('pause', () => call('POST', '/api/pauses', { from, to }), 'Pausa guardada.');
  }

  protected removePause(id: number) {
    return this.run('pause', () => call('DELETE', `/api/pauses/${id}`), 'Pausa quitada.');
  }
}
