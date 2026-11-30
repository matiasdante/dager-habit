import { ChangeDetectionStrategy, Component, ElementRef, WritableSignal, afterRenderEffect, computed, inject, signal, viewChild } from '@angular/core';
import { call } from './api';
import { Access } from './access';
import { AiSettings } from './ai-settings';
import { Backups } from './backups';
import { FieldFeedback, FormFeedback, FormNotice } from './form-feedback';
import { Reminders } from './reminders';
import { SoundEffects } from './sound-effects';
import { SETTINGS_SECTIONS, SettingsSection, Store, addDays, shortDay } from './store';

const SECTION_COPY: Record<SettingsSection, { title: string; description: string; icon: string }> = {
  habito: { title: 'Hábito', description: 'Pausas, plantas y zona horaria', icon: 'M12 20V9m0 5Q5 14 5 6q7 0 7 8m0 2q7 0 7-8-7 0-7 8M7 20h10' },
  avisos: { title: 'Avisos y sonido', description: 'Recordatorios y efectos de la app', icon: 'M9 18h6m-5 2a2 2 0 004 0M5 16h14l-2-3V9a5 5 0 00-10 0v4z' },
  ia: { title: 'Repaso con IA', description: 'Preguntas diarias y proveedor', icon: 'M5 4h14v16H5zM9.5 9a2.5 2.5 0 1 1 3.5 2.3c-.8.4-1 1-1 1.7m0 3h.01' },
  cuenta: { title: 'Cuenta y acceso', description: 'Sesión, contraseña y personas', icon: 'M20 21v-2a4 4 0 00-4-4H8a4 4 0 00-4 4v2m12-13a4 4 0 11-8 0 4 4 0 018 0z' },
  datos: { title: 'Datos y respaldo', description: 'Copias, importación y privacidad', icon: 'M4 4h16v5H4zm2 5v11h12V9m-9 4h6' },
};

@Component({
  selector: 'app-settings',
  imports: [Access, AiSettings, Backups, Reminders, FieldFeedback, FormNotice],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section id="ajustes" class="workspace-page settings" [class.settings-detail]="store.settingsSection()" aria-labelledby="settings-title">
      <header class="page-heading">
        <h1 #overview id="settings-title" tabindex="-1">Ajustes</h1>
      </header>
      <div class="settings-layout">
        <nav class="settings-nav" aria-label="Secciones de ajustes">
          @for (section of sections; track section) {
            @let item = copy[section];
            <a [href]="'#ajustes/' + section" class="settings-link" [attr.aria-current]="current() === section ? 'page' : null"
               (click)="navigate($event, section)">
              <svg viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round">
                <path [attr.d]="item.icon" />
              </svg>
              <span><strong>{{ item.title }}</strong><small>{{ item.description }}</small></span>
              <svg class="settings-chevron" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><path d="m9 6 6 6-6 6"/></svg>
            </a>
          }
        </nav>

        <section class="settings-content" aria-labelledby="settings-section-title">
          <div class="settings-section-heading">
            <a class="settings-back" href="#ajustes" (click)="navigate($event, null)">
              <svg viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><path d="m15 6-6 6 6 6"/></svg>
              Todos los ajustes
            </a>
            <h2 #sectionTitle id="settings-section-title" tabindex="-1">{{ copy[current()].title }}</h2>
          </div>
          @switch (current()) {
            @case ('habito') {
              <section class="ficha settings-card">
                <h3>Pausa</h3>
                <p class="hint">Elegí los días en que querés dejar tu planta en pausa.</p>
                @if (store.pauses().length) {
                  <ul class="plain">
                    @for (pause of store.pauses(); track pause.id) {
                      <li><span class="mono">{{ day(pause.from) }} al {{ day(pause.to) }}</span>
                        <button type="button" class="link" [attr.aria-label]="'Quitar pausa del ' + day(pause.from) + ' al ' + day(pause.to)"
                          (click)="removePause(pause.id)" [disabled]="pauseBusy()">Quitar</button></li>
                    }
                  </ul>
                }
                <form #pauseForm class="search" (submit)="$event.preventDefault(); addPause(pauseForm, from.value, to.value)">
                  <div class="pair dates">
                    <div class="field small">
                      <label for="pause-from">Desde</label>
                      <input #from id="pause-from" name="from" type="date" [value]="today()" [min]="today()" [fieldFeedback]="pauseFeedback" required>
                      @if (pauseFeedback.fields()['from']; as error) { <span class="field-error" id="pause-from-error">{{ error }}</span> }
                    </div>
                    <div class="field small">
                      <label for="pause-to">Hasta</label>
                      <input #to id="pause-to" name="to" type="date" [value]="defaultEnd()" [min]="today()" [fieldFeedback]="pauseFeedback" required>
                      @if (pauseFeedback.fields()['to']; as error) { <span class="field-error" id="pause-to-error">{{ error }}</span> }
                    </div>
                  </div>
                  <button type="submit" class="secondary" [disabled]="pauseBusy()">Pausar esos días</button>
                </form>
                <app-form-notice [feedback]="pauseFeedback" />
              </section>

              <section class="ficha settings-card">
                <h3>Tus plantas</h3>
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

              <section class="ficha settings-card">
                <h3>Zona horaria</h3>
                <p>Cada día cierra a medianoche en <strong class="mono">{{ store.me()?.timeZone }}</strong>.</p>
                @if (device() !== store.me()?.timeZone) {
                  <button type="button" class="secondary" (click)="useDevice()" [disabled]="zoneBusy()">Usar la de este dispositivo ({{ device() }})</button>
                }
                <app-form-notice [feedback]="zoneFeedback" />
              </section>
            }
            @case ('avisos') {
              <app-reminders class="ficha settings-card" />
              <section class="ficha settings-card">
                <h3>Sonido</h3>
                <label class="check-option">
                  <input type="checkbox" [checked]="sounds.enabled()" (change)="sounds.setEnabled($any($event.target).checked)">
                  Efectos de sello, riego y repaso
                </label>
              </section>
            }
            @case ('ia') { <app-ai-settings class="ficha settings-card" /> }
            @case ('cuenta') { <app-access class="settings-content-stack" /> }
            @case ('datos') {
              @if (store.me()?.isAdmin) { <app-backups class="settings-content-stack" /> }
              <section class="ficha settings-card">
                <h3>Respaldo de la versión anterior</h3>
                <p class="hint" id="backup-help">Importá el respaldo (.json) para recuperar tus libros y sesiones cerradas. Los repasos se reprograman para los próximos días.</p>
                <div class="field">
                  <label for="backup-file">Archivo de respaldo</label>
                  <input id="backup-file" name="backup" type="file" accept="application/json,.json"
                    [fieldFeedback]="backupFeedback" fieldHelp="backup-help" (change)="importFile($event)" [disabled]="importing()">
                  @if (backupFeedback.fields()['backup']; as error) { <span class="field-error" id="backup-file-error">{{ error }}</span> }
                </div>
                <app-form-notice [feedback]="backupFeedback" />
              </section>
              <section class="ficha settings-card">
                <h3>Tus datos</h3>
                <p>Tus lecturas se guardan en tu servidor. La búsqueda de libros consulta un catálogo externo y los recordatorios llegan cifrados a tu navegador.</p>
                <p>El borrador del volcado se guarda en este dispositivo hasta que lo selles o lo descartes.</p>
              </section>
            }
          }
        </section>
      </div>
    </section>
  `,
})
export class Settings {
  protected readonly store = inject(Store);
  protected readonly sounds = inject(SoundEffects);
  protected readonly sections = SETTINGS_SECTIONS;
  protected readonly copy = SECTION_COPY;
  protected readonly current = computed(() => this.store.settingsSection() ?? 'habito');
  protected readonly pauseFeedback = new FormFeedback();
  protected readonly zoneFeedback = new FormFeedback();
  protected readonly backupFeedback = new FormFeedback();
  protected readonly pauseBusy = signal(false);
  protected readonly zoneBusy = signal(false);
  protected readonly importing = signal(false);
  protected readonly device = signal(Intl.DateTimeFormat().resolvedOptions().timeZone);
  protected readonly today = computed(() => this.store.reviews()?.today ?? new Date().toISOString().slice(0, 10));
  protected readonly defaultEnd = computed(() => addDays(this.today(), 6));
  protected readonly lives = computed(() => (this.store.plant()?.lives ?? [])
    .map((life, index) => ({ ...life, number: index + 1 })).reverse());
  private readonly overview = viewChild<ElementRef<HTMLElement>>('overview');
  private readonly sectionTitle = viewChild<ElementRef<HTMLElement>>('sectionTitle');

  constructor() {
    let previous = this.store.settingsSection();
    afterRenderEffect(() => {
      const section = this.store.settingsSection();
      if (section === previous) return;
      previous = section;
      (section ? this.sectionTitle() : this.overview())?.nativeElement.focus();
    });
  }

  protected navigate(event: MouseEvent, section: SettingsSection | null) {
    if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    this.store.goSettings(section);
  }

  protected day(value: string) { return shortDay(value); }

  private async run(feedback: FormFeedback, busy: WritableSignal<boolean>, action: () => Promise<unknown>, ok: string, form?: HTMLFormElement) {
    if (busy()) return;
    busy.set(true);
    feedback.clear();
    try {
      await action();
      feedback.success(ok);
      await this.store.refresh();
    } catch (error) {
      feedback.report(error, form);
    } finally { busy.set(false); }
  }

  protected async importFile(event: Event) {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file || this.importing()) return;
    this.backupFeedback.clear();
    if (file.size > 5_000_000) { this.backupFeedback.rejectField(input, 'El archivo pesa más de 5 MB.'); return; }

    this.importing.set(true);
    try {
      let backup: unknown;
      try { backup = JSON.parse(await file.text()); }
      catch { this.backupFeedback.rejectField(input, 'Ese archivo no es un respaldo JSON válido.'); return; }
      const result = await call<{ books: number; sessions: number }>('POST', '/api/import', backup);
      const books = result.books === 1 ? '1 libro' : `${result.books} libros`;
      const sessions = result.sessions === 1 ? '1 sesión' : `${result.sessions} sesiones`;
      this.backupFeedback.success(`Importé ${books} y ${sessions}. Tus repasos vuelven a empezar en los próximos días.`);
      await this.store.refresh();
    } catch (error) {
      this.backupFeedback.report(error, input);
    } finally { this.importing.set(false); }
  }

  protected useDevice() {
    return this.run(this.zoneFeedback, this.zoneBusy, () => call('PUT', '/api/me/time-zone', { timeZone: this.device() }), 'Listo, usamos la zona de este dispositivo.');
  }

  protected addPause(form: HTMLFormElement, from: string, to: string) {
    return this.run(this.pauseFeedback, this.pauseBusy, () => call('POST', '/api/pauses', { from, to }), 'Pausa guardada.', form);
  }

  protected removePause(id: number) {
    return this.run(this.pauseFeedback, this.pauseBusy, () => call('DELETE', `/api/pauses/${id}`), 'Pausa quitada.');
  }
}
