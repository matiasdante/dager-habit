import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { call, downloadBackup } from './api';
import { FieldFeedback, FormFeedback, FormNotice } from './form-feedback';
import { Store } from './store';

interface BackupStatus { time: string | null; everyDays: number | null; lastAutomatic: string | null }

@Component({
  selector: 'app-backups',
  imports: [FieldFeedback, FormNotice],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ficha settings-card">
      <h3>Copia manual</h3>
      <p class="hint">Descargá la base SQLite con tus libros, repasos y el estado de tus plantas. Guardala en un lugar privado.</p>
      @if (!canDownload()) {
        <p class="hint">Abrí la app por HTTPS o desde localhost para descargar la base.</p>
      } @else if (!confirming()) {
        <button #downloadButton type="button" class="secondary" (click)="openDownload()">Crear copia manual</button>
      } @else {
        <form #manual class="search" (submit)="$event.preventDefault(); download(manual)">
          <div class="field">
            <label for="copy-password">Contraseña de administración</label>
            <input #passwordInput id="copy-password" name="password" type="password" autocomplete="current-password" [fieldFeedback]="downloadFeedback" required>
            @if (downloadFeedback.fields()['password']; as error) { <span id="copy-password-error" class="field-error">{{ error }}</span> }
          </div>
          @if (store.auth()?.totpEnabled) {
            <div class="field">
              <label for="copy-code">Código de verificación</label>
              <input id="copy-code" name="code" type="text" autocomplete="one-time-code" autocapitalize="off" [fieldFeedback]="downloadFeedback" required>
              @if (downloadFeedback.fields()['code']; as error) { <span id="copy-code-error" class="field-error">{{ error }}</span> }
            </div>
          }
          <div class="pair">
            <button type="submit" class="primary" [disabled]="downloading()">Descargar SQLite</button>
            <button type="button" class="secondary" (click)="closeDownload()" [disabled]="downloading()">Cancelar</button>
          </div>
        </form>
      }
      <app-form-notice [feedback]="downloadFeedback" />
    </section>

    <section class="ficha settings-card">
      <h3>Copia automática</h3>
      <p class="hint">El servidor guarda la última copia en <code>backups/automatic.sqlite</code>, dentro del volumen de datos.</p>
      @if (status(); as state) {
        <p>{{ state.lastAutomatic ? 'Última copia: ' + format(state.lastAutomatic) : 'Todavía no hay una copia automática.' }}</p>
        <form #automatic class="search" (submit)="$event.preventDefault(); save(automatic, time.value, +days.value)">
          <div class="pair schedule-fields">
            <div class="field">
              <label for="copy-days">Frecuencia</label>
              <select #days id="copy-days" name="everyDays" [value]="state.everyDays ?? 1" [fieldFeedback]="scheduleFeedback">
                <option value="1">Diaria</option><option value="7">Semanal</option>
              </select>
              @if (scheduleFeedback.fields()['everyDays']; as error) { <span id="copy-days-error" class="field-error">{{ error }}</span> }
            </div>
            <div class="field">
              <label for="copy-time">Hora (UTC)</label>
              <input #time id="copy-time" name="time" type="time" [value]="state.time ?? '03:00'" [fieldFeedback]="scheduleFeedback" required>
              @if (scheduleFeedback.fields()['time']; as error) { <span id="copy-time-error" class="field-error">{{ error }}</span> }
            </div>
          </div>
          <div class="pair">
            <button type="submit" class="primary" [disabled]="saving()">{{ state.time ? 'Guardar horario' : 'Activar copia automática' }}</button>
            @if (state.time) {
              <button type="button" class="secondary" (click)="save(automatic, null, null)" [disabled]="saving()">Desactivar copia automática</button>
            }
          </div>
        </form>
      } @else if (!scheduleFeedback.notice()) {
        <p class="hint" role="status">Cargando configuración…</p>
      }
      <app-form-notice [feedback]="scheduleFeedback" />
    </section>
  `,
})
export class Backups {
  protected readonly store = inject(Store);
  protected readonly status = signal<BackupStatus | null>(null);
  protected readonly confirming = signal(false);
  protected readonly downloading = signal(false);
  protected readonly saving = signal(false);
  protected readonly downloadFeedback = new FormFeedback();
  protected readonly scheduleFeedback = new FormFeedback();
  protected readonly canDownload = computed(() => this.store.auth()?.https || this.store.auth()?.localSetup);
  private readonly passwordInput = viewChild<ElementRef<HTMLInputElement>>('passwordInput');
  private readonly downloadButton = viewChild<ElementRef<HTMLButtonElement>>('downloadButton');

  constructor() { void this.load(); }

  private async load() {
    try { this.status.set(await call<BackupStatus>('GET', '/api/backups')); }
    catch (error) { this.scheduleFeedback.report(error); }
  }

  protected format(value: string) {
    return new Intl.DateTimeFormat('es-AR', { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value));
  }

  protected openDownload() {
    this.downloadFeedback.clear();
    this.confirming.set(true);
    requestAnimationFrame(() => this.passwordInput()?.nativeElement.focus());
  }

  protected closeDownload() {
    this.confirming.set(false);
    this.downloadFeedback.clear();
    requestAnimationFrame(() => this.downloadButton()?.nativeElement.focus());
  }

  protected async download(form: HTMLFormElement) {
    if (this.downloading()) return;
    this.downloading.set(true);
    this.downloadFeedback.clear();
    const fields = new FormData(form);
    try {
      await downloadBackup(String(fields.get('password') ?? ''), String(fields.get('code') ?? ''));
      this.closeDownload();
      this.downloadFeedback.success('Descarga de la base iniciada.');
    } catch (error) { this.downloadFeedback.report(error, form); }
    finally { this.downloading.set(false); }
  }

  protected async save(form: HTMLFormElement, time: string | null, everyDays: number | null) {
    if (this.saving()) return;
    this.saving.set(true);
    this.scheduleFeedback.clear();
    try {
      await call('PUT', '/api/backups', { time, everyDays });
      this.scheduleFeedback.success(time ? 'Horario de la copia automática guardado.' : 'Copia automática desactivada.');
      await this.load();
    } catch (error) { this.scheduleFeedback.report(error, form); }
    finally { this.saving.set(false); }
  }
}
