import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { call, messageOf } from './api';
import { Access } from './access';
import { Reminders } from './reminders';
import { Store, addDays, shortDay } from './store';

@Component({
  selector: 'app-settings',
  imports: [Access, Reminders],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ficha" aria-labelledby="settings-title">
      <h1 id="settings-title" class="rule">Ajustes</h1>
      @if (message()) { <p [class]="failed() ? 'error' : 'note'" [attr.role]="failed() ? 'alert' : 'status'">{{ message() }}</p> }

      <h2 class="label" id="pause-title">Pausa</h2>
      <p class="hint">Si viajás o estás enfermo, pausá: esos días no cuentan ni marchitan la planta.</p>
      <ul class="plain" aria-labelledby="pause-title">
        @for (pause of store.pauses(); track pause.id) {
          <li><span class="mono">{{ day(pause.from) }} al {{ day(pause.to) }}</span>
            <button type="button" class="link" (click)="removePause(pause.id)">Quitar</button></li>
        }
      </ul>
      <div class="pair dates">
        <label class="field small">Desde <input #from type="date" [value]="today()" [min]="today()"></label>
        <label class="field small">Hasta <input #to type="date" [value]="defaultEnd()" [min]="today()"></label>
      </div>
      <button type="button" class="secondary" (click)="addPause(from.value, to.value)">Pausar esos días</button>

      <h2 class="label">Tus plantas</h2>
      <ul class="lives">
        @for (life of lives(); track life.number) {
          <li class="mini" [style.--tilt.deg]="life.number % 2 ? -1.5 : 1.5">
            <span class="mono">Vida {{ life.number }} · {{ life.fulfilledDays }} días</span>
            <span>{{ day(life.plantedOn) }} {{ life.diedOn ? '→ ' + day(life.diedOn) : '→ en curso' }}</span>
          </li>
        } @empty {
          <li class="empty">Tu primera planta aparece cuando hagas tu primer repaso o volcado.</li>
        }
      </ul>

      <app-reminders />

      <h2 class="label">Zona horaria</h2>
      <p>Cada día cierra a medianoche en <strong class="mono">{{ store.me()?.timeZone }}</strong>.</p>
      @if (device() !== store.me()?.timeZone) {
        <button type="button" class="secondary" (click)="useDevice()">Usar la de este dispositivo ({{ device() }})</button>
      }

      <app-access />

      <h2 class="label">Respaldo de la versión anterior</h2>
      <p class="hint">Si usabas la versión anterior, exportá el respaldo (.json) desde ella y elegilo acá. Traemos tus libros y tus sesiones cerradas; los repasos arrancan de nuevo en los próximos días.</p>
      <label class="field">Archivo de respaldo
        <input type="file" accept="application/json,.json" (change)="importFile($event)">
      </label>

      <h2 class="label">Tus datos</h2>
      <p class="hint">Todo vive en tu servidor, en un solo archivo. Nada se envía a terceros salvo la búsqueda de libros.</p>
    </section>
  `,
})
export class Settings {
  protected readonly store = inject(Store);
  protected readonly message = signal('');
  protected readonly failed = signal(false);
  protected readonly device = signal(Intl.DateTimeFormat().resolvedOptions().timeZone);
  protected readonly today = computed(() => this.store.reviews()?.today ?? new Date().toISOString().slice(0, 10));
  protected readonly defaultEnd = computed(() => addDays(this.today(), 6));
  protected readonly lives = computed(() => (this.store.plant()?.lives ?? [])
    .map((life, index) => ({ ...life, number: index + 1 })).reverse());

  protected day(value: string) { return shortDay(value); }

  private async run(action: () => Promise<unknown>, ok: string) {
    try {
      await action();
      this.message.set(ok);
      this.failed.set(false);
      await this.store.refresh();
    } catch (error) {
      this.message.set(messageOf(error));
      this.failed.set(true);
    }
  }

  protected async importFile(event: Event) {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (file.size > 5_000_000) { this.message.set('El archivo pesa más de 5 MB.'); this.failed.set(true); return; }
    let backup: unknown;
    try { backup = JSON.parse(await file.text()); }
    catch { this.message.set('Ese archivo no es un respaldo válido.'); this.failed.set(true); return; }
    try {
      const result = await call<{ books: number; sessions: number }>('POST', '/api/import', backup);
      this.message.set(`Traje ${result.books} libros y ${result.sessions} sesiones. Tus repasos vuelven a empezar en los próximos días.`);
      this.failed.set(false);
      await this.store.refresh();
    } catch (error) {
      this.message.set(messageOf(error));
      this.failed.set(true);
    }
  }

  protected useDevice() {
    return this.run(() => call('PUT', '/api/me/time-zone', { timeZone: this.device() }), 'Listo, usamos la zona de este dispositivo.');
  }

  protected addPause(from: string, to: string) {
    return this.run(() => call('POST', '/api/pauses', { from, to }), 'Pausa guardada.');
  }

  protected removePause(id: number) {
    return this.run(() => call('DELETE', `/api/pauses/${id}`), 'Pausa quitada.');
  }
}
