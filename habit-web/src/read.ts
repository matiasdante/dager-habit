import { ChangeDetectionStrategy, Component, ElementRef, OnDestroy, afterRenderEffect, computed, inject, signal, viewChild } from '@angular/core';
import { call, messageOf } from './api';
import { ActivitySeal } from './activity-seal';
import { SoundEffects } from './sound-effects';
import { Store, shortDay } from './store';

type Step = 'setup' | 'reading' | 'recall' | 'done';

@Component({
  selector: 'app-read',
  imports: [ActivitySeal],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ficha" aria-labelledby="read-title">
      @switch (step()) {
        @case ('setup') {
          <h1 id="read-title" class="rule">Leer</h1>
          <label class="field">Libro
            <select (change)="bookId.set(+$any($event.target).value)">
              @for (book of books(); track book.id) { <option [value]="book.id" [selected]="book.id === bookId()">{{ book.title }}</option> }
            </select>
          </label>
          <fieldset class="chips" [attr.aria-describedby]="minutes() ? null : 'reading-rewards'">
            <legend>¿Cuánto vas a leer?</legend>
            @for (option of options; track option.label) {
              <label><input type="radio" name="minutes" [checked]="minutes() === option.value" (change)="minutes.set(option.value)">
                <span>{{ option.label }}</span></label>
            }
          </fieldset>
          @if (!minutes()) {
            <div id="reading-rewards" class="reading-rewards">
              <p><strong>1 hora</strong> cuenta como dos días de crecimiento, una vez por día.</p>
              <p><strong>Más de 2 horas</strong> también te da un abono por día. Guardá el volcado para acreditar las recompensas.</p>
            </div>
          }
          <button type="button" class="primary" (click)="start()" [disabled]="busy() || !bookId()">Empezar</button>
        }
        @case ('reading') {
          <h1 #stepTitle id="read-title" class="rule" tabindex="-1">Leyendo</h1>
          <p class="clock mono" role="timer" aria-live="off">{{ clock() }}</p>
          @if (minutes()) { <p class="hint clock-note">Podés seguir leyendo cuando termine el tiempo.</p> }
          @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
          <button type="button" class="primary" (click)="finishReading()" [disabled]="busy()">Terminé de leer</button>
          <audio #music preload="none" loop src="/media/reading-ambience.mp3"
            (play)="musicPlaying.set(true)" (pause)="musicPlaying.set(false)" (error)="musicFailed()"></audio>
          <button type="button" class="audio" [attr.aria-pressed]="musicPlaying()" (click)="toggleMusic(music)">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.65" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              @if (musicPlaying()) {
                <path d="M9 5H6v14h3zM18 5h-3v14h3z" />
              } @else {
                <path d="M9 18V6l11-2v11M9 18c0 1-1.3 2-3 2s-3-.7-3-1.7 1.3-2 3-2c1.6-.1 3 .7 3 1.7zm11-3c0 1-1.3 2-3 2s-3-.7-3-1.7 1.3-2 3-2c1.6-.1 3 .7 3 1.7z" />
              }
            </svg>
            Música ambiente
          </button>
          @if (musicError()) { <p class="hint" role="status">{{ musicError() }}</p> }
        }
        @case ('recall') {
          <h1 #stepTitle id="read-title" class="rule" tabindex="-1">Volcado</h1>
          <div class="field">
            <label for="reading-recall">¿Qué recordás de lo que leíste?</label>
            <span id="recall-help" class="hint">Escribilo o dictalo con el micrófono del teclado, sin mirar el libro.</span>
            <textarea id="reading-recall" aria-describedby="recall-help" [value]="recall()" (input)="recall.set($any($event.target).value)" rows="7" maxlength="5000"
              placeholder="Con tus palabras, sin ordenar nada."></textarea>
          </div>
          <label class="field small">Hasta qué página llegaste (opcional)
            <input type="number" inputmode="numeric" min="0" [max]="book()?.totalPages ?? 100000" [value]="pageTo()" (input)="pageTo.set($any($event.target).value)">
          </label>
          @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
          <button type="button" class="primary" (click)="seal()" [disabled]="busy()">Sellar</button>
        }
        @case ('done') {
          <h1 #stepTitle id="read-title" class="rule" tabindex="-1">Lectura guardada</h1>
          <app-activity-seal [activityId]="activityId()" />
          @if (dueOn()) { <p>Tu primer repaso es el <strong class="mono">{{ dueOn() }}</strong>.</p> }
          @else { <p>Quedó guardada la sesión. Sin volcado no hay repaso.</p> }
          <button type="button" class="primary" (click)="store.close()">Volver a Hoy</button>
        }
      }
      @if (step() === 'setup' && error()) { <p class="error" role="alert">{{ error() }}</p> }
      @if (step() !== 'done') { <button type="button" class="link" (click)="store.close()">Cancelar</button> }
    </section>
  `,
})
export class Read implements OnDestroy {
  protected readonly store = inject(Store);
  protected readonly options = [{ label: '15 min', value: 15 }, { label: '30 min', value: 30 }, { label: 'Libre', value: 0 }];
  protected readonly step = signal<Step>('setup');
  protected readonly books = computed(() => this.store.books().filter(book => !book.archived));
  protected readonly bookId = signal(0);
  protected readonly minutes = signal(15);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly dueOn = signal('');
  protected readonly activityId = signal<number | null>(null);
  protected readonly now = signal(Date.now());
  protected readonly recall = signal('');
  protected readonly pageTo = signal('');
  protected readonly musicPlaying = signal(false);
  protected readonly musicError = signal('');

  private readonly stepTitle = viewChild<ElementRef<HTMLElement>>('stepTitle');
  private readonly music = viewChild<ElementRef<HTMLAudioElement>>('music');
  private readonly sounds = inject(SoundEffects);
  private sessionId = 0;
  private startedAt = 0;
  private timer: ReturnType<typeof setInterval> | undefined;

  protected readonly book = computed(() => this.books().find(book => book.id === this.bookId()));
  protected readonly clock = computed(() => {
    const spent = Math.max(0, Math.floor((this.now() - this.startedAt) / 1000));
    const seconds = this.minutes() ? Math.max(0, this.minutes() * 60 - spent) : spent;
    const hours = Math.floor(seconds / 3600);
    const minutes = String(Math.floor(seconds / 60) % 60).padStart(2, '0');
    const remainder = String(seconds % 60).padStart(2, '0');
    return hours ? `${hours}:${minutes}:${remainder}` : `${minutes}:${remainder}`;
  });

  constructor() {
    const flow = this.store.flow();
    const wanted = flow?.kind === 'read' ? flow.bookId : undefined;
    this.bookId.set(wanted ?? this.store.activeBook()?.id ?? this.books()[0]?.id ?? 0);
    afterRenderEffect(() => {
      if (this.step() !== 'setup') this.stepTitle()?.nativeElement.focus();
    });
  }

  ngOnDestroy() {
    clearInterval(this.timer);
    this.music()?.nativeElement.pause();
  }

  protected async toggleMusic(audio: HTMLAudioElement) {
    this.musicError.set('');
    if (!audio.paused) { audio.pause(); return; }
    try { await audio.play(); }
    catch (error) {
      if (!(error instanceof DOMException && error.name === 'AbortError')) this.musicFailed();
    }
  }

  protected musicFailed() {
    this.musicPlaying.set(false);
    this.musicError.set('No pude reproducir la música. Podés seguir leyendo.');
  }

  protected async start() {
    this.busy.set(true);
    this.error.set('');
    try {
      const session = await call<{ id: number }>('POST', '/api/sessions', { bookId: this.bookId(), minutes: this.minutes() || null });
      this.sessionId = session.id;
      this.startedAt = Date.now();
      this.now.set(this.startedAt);
      this.timer = setInterval(() => this.now.set(Date.now()), 1000);
      this.pageTo.set(String(this.book()?.page ?? ''));
      this.step.set('reading');
    } catch (error) {
      this.error.set(messageOf(error));
    }
    this.busy.set(false);
  }

  protected async finishReading() {
    this.error.set('');
    this.busy.set(true);
    this.music()?.nativeElement.pause();
    try {
      if (!this.minutes()) await call('POST', `/api/sessions/${this.sessionId}/stop-reading`);
      clearInterval(this.timer);
      this.step.set('recall');
    } catch (error) {
      this.error.set(messageOf(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async seal() {
    this.sounds.prepare(Boolean(this.recall().trim()));
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await call<{ dueOn: string | null; activityId?: number | null }>('POST', `/api/sessions/${this.sessionId}/finish`, {
        pageTo: this.pageTo().trim() === '' ? null : Number(this.pageTo()),
        recall: this.recall(),
      });
      this.dueOn.set(result.dueOn ? shortDay(result.dueOn) : '');
      this.activityId.set(result.activityId ?? null);
      this.step.set('done');
    } catch (error) {
      this.error.set(messageOf(error));
    }
    this.busy.set(false);
  }
}
