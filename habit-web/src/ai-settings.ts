import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { call } from './api';
import { FieldFeedback, FormFeedback, FormNotice } from './form-feedback';
import { Store } from './store';

interface Provider { id: string; label: string; needsUrl: boolean; needsKey: boolean }
interface Preference { provider: string; model: string; baseUrl: string | null; hasKey: boolean; useTimer: boolean }
interface AiSettingsData { preference: Preference | null; providers: Provider[] }

@Component({
  selector: 'app-ai-settings',
  imports: [FieldFeedback, FormNotice],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h3>Proveedor de IA</h3>
    <p class="hint">Cuando lo actives, el proveedor recibe fragmentos de hasta tres volcados recientes para armar tu repaso antes de leer. El uso puede tener costo según tu proveedor.</p>
    @if (settings(); as data) {
      <p class="hint">{{ data.preference ? 'Repaso diario activo.' : 'Repaso diario desactivado.' }}</p>
      @if (secure()) {
        <form #form class="search" (submit)="$event.preventDefault(); save(form)">
          <div class="field">
            <label for="ai-provider">Proveedor</label>
            <select #providerControl id="ai-provider" name="provider" [fieldFeedback]="feedback"
              (change)="pickProvider(providerControl.value, form)" [disabled]="busy()" required>
              <option value="" [selected]="!selected()" disabled>Elegí un proveedor</option>
              @for (option of data.providers; track option.id) {
                <option [value]="option.id" [selected]="option.id === selected()">{{ option.label }}</option>
              }
            </select>
            @if (feedback.fields()['provider']; as error) { <span id="ai-provider-error" class="field-error">{{ error }}</span> }
          </div>
          @if (provider(); as option) {
            @if (option.needsUrl) {
              <div class="field">
                <label for="ai-url">URL base</label>
                <input id="ai-url" name="baseUrl" type="url" inputmode="url" autocomplete="off" autocapitalize="off" spellcheck="false"
                  placeholder="https://modelos.ejemplo.com/v1" [value]="savedForProvider()?.baseUrl ?? ''" maxlength="400"
                  [fieldFeedback]="feedback" fieldHelp="ai-url-help" [disabled]="busy()" required>
                <span id="ai-url-help" class="hint">Usá la base de Chat Completions, accesible desde tu servidor. Su origen tiene que figurar en <code>HABIT_AI_ORIGINS</code>.</span>
                @if (feedback.fields()['baseUrl']; as error) { <span id="ai-url-error" class="field-error">{{ error }}</span> }
              </div>
            }
            <div class="field">
              <label for="ai-model">Modelo</label>
              <input id="ai-model" name="model" type="text" autocomplete="off" autocapitalize="off" spellcheck="false"
                [value]="savedForProvider()?.model ?? ''" maxlength="160" [fieldFeedback]="feedback" fieldHelp="ai-model-help" [disabled]="busy()" required>
              <span id="ai-model-help" class="hint">{{ option.id === 'opencode' ? 'Usá el identificador del modelo de OpenCode Console para Chat Completions.' : 'Copiá el identificador del modelo tal como figura en el proveedor.' }}</span>
              @if (feedback.fields()['model']; as error) { <span id="ai-model-error" class="field-error">{{ error }}</span> }
            </div>
            <div class="field">
              <label for="ai-key">Clave de API{{ option.needsKey ? '' : ' (opcional)' }}</label>
              <input id="ai-key" name="apiKey" type="password" autocomplete="off" autocapitalize="off" spellcheck="false" maxlength="2048"
                [fieldFeedback]="feedback" fieldHelp="ai-key-help" [disabled]="busy()" [required]="option.needsKey && !savedForProvider()?.hasKey">
              <span id="ai-key-help" class="hint">{{ savedForProvider()?.hasKey ? 'Dejala vacía para conservar la clave con la misma configuración de proveedor y URL.' : 'La clave se guarda cifrada en tu servidor.' }}</span>
              @if (feedback.fields()['apiKey']; as error) { <span id="ai-key-error" class="field-error">{{ error }}</span> }
            </div>
          }
          <label class="check-option">
            <input name="useTimer" type="checkbox" [checked]="data.preference?.useTimer ?? true" [disabled]="busy()">
            30 segundos por pregunta
          </label>
          <button type="submit" class="primary" [disabled]="busy() || !provider()">{{ data.preference ? 'Guardar proveedor' : 'Activar repaso diario' }}</button>
        </form>
      } @else {
        <p class="hint">Abrí la app por HTTPS o desde localhost para configurar el proveedor.</p>
      }
      @if (data.preference) {
        @if (confirmDisable()) {
          <div class="note ai-disable">
            <p>Esto borra la configuración, la clave y el repaso guardado.</p>
            <div class="pair">
              <button type="button" class="secondary" (click)="disable()" [disabled]="busy()">Desactivar y borrar</button>
              <button #keepSettings type="button" class="link" (click)="cancelDisable()" [disabled]="busy()">Conservar</button>
            </div>
          </div>
        } @else {
          <button #disableButton type="button" class="secondary" (click)="askDisable()" [disabled]="busy()">Desactivar repaso…</button>
        }
      }
    } @else if (feedback.notice()) {
      <button type="button" class="secondary" (click)="load()">Reintentar</button>
    } @else {
      <p class="hint" role="status">Cargando proveedores…</p>
    }
    <app-form-notice [feedback]="feedback" />
  `,
})
export class AiSettings {
  private readonly store = inject(Store);
  private readonly keepSettings = viewChild<ElementRef<HTMLButtonElement>>('keepSettings');
  private readonly disableButton = viewChild<ElementRef<HTMLButtonElement>>('disableButton');
  private readonly providerControl = viewChild<ElementRef<HTMLSelectElement>>('providerControl');
  protected readonly settings = signal<AiSettingsData | null>(null);
  protected readonly selected = signal('');
  protected readonly busy = signal(false);
  protected readonly confirmDisable = signal(false);
  protected readonly feedback = new FormFeedback();
  protected readonly secure = computed(() => this.store.auth()?.https || this.store.auth()?.localSetup);
  protected readonly provider = computed(() => this.settings()?.providers.find(item => item.id === this.selected()));
  protected readonly savedForProvider = computed(() => {
    const preference = this.settings()?.preference;
    return preference?.provider === this.selected() ? preference : null;
  });

  constructor() { void this.load(); }

  protected async load() {
    this.feedback.clear();
    try { await this.refresh(); }
    catch (error) { this.feedback.report(error); }
  }

  private async refresh() {
    const data = await call<AiSettingsData>('GET', '/api/ai');
    this.settings.set(data);
    this.selected.set(data.preference?.provider ?? '');
    this.store.me.update(me => me && { ...me, aiEnabled: !!data.preference });
  }

  protected pickProvider(provider: string, form: HTMLFormElement) {
    const key = form.elements.namedItem('apiKey');
    if (key instanceof HTMLInputElement) key.value = '';
    this.feedback.clear();
    this.selected.set(provider);
  }

  protected askDisable() {
    this.confirmDisable.set(true);
    requestAnimationFrame(() => this.keepSettings()?.nativeElement.focus());
  }

  protected cancelDisable() {
    this.confirmDisable.set(false);
    requestAnimationFrame(() => this.disableButton()?.nativeElement.focus());
  }

  protected async save(form: HTMLFormElement) {
    if (this.busy()) return;
    const fields = new FormData(form);
    const key = form.elements.namedItem('apiKey');
    this.busy.set(true);
    this.feedback.clear();
    try {
      await call('PUT', '/api/ai', {
        provider: this.selected(), model: fields.get('model'), baseUrl: fields.get('baseUrl'), apiKey: fields.get('apiKey'), useTimer: fields.has('useTimer'),
      });
      if (key instanceof HTMLInputElement) key.value = '';
      await this.refresh();
      this.feedback.success('Proveedor guardado. El repaso diario está activo.');
    } catch (error) { this.feedback.report(error, form); }
    finally { this.busy.set(false); }
  }

  protected async disable() {
    if (this.busy()) return;
    this.busy.set(true);
    this.feedback.clear();
    try {
      await call('DELETE', '/api/ai');
      this.confirmDisable.set(false);
      await this.refresh();
      this.feedback.success('Desactivé el repaso diario y borré la configuración.');
      requestAnimationFrame(() => this.providerControl()?.nativeElement.focus());
    } catch (error) { this.feedback.report(error); }
    finally { this.busy.set(false); }
  }
}
