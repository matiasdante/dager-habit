import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, output, signal, viewChild } from '@angular/core';
import { call, messageOf } from './api';
import { SoundEffects } from './sound-effects';

interface QuizTimer { limitMs: number; remainingMs: number }
interface QuizQuestion { day: string; index: number; total: number; question: string; choices: string[]; timer: QuizTimer | null }
interface QuizFeedback { correctIndex: number; explanation: string; correct: number; expired: boolean; hasNext: boolean }

@Component({
  selector: 'app-daily-quiz',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (loading()) {
      <p class="hint" role="status">Armando el repaso de hoy…</p>
    } @else if (failure()) {
      <p class="error" role="alert">{{ failure() }}</p>
      <button #retry type="button" class="secondary" (click)="load()" [disabled]="leaving()">Reintentar</button>
    } @else if (question(); as item) {
      @let result = feedback();
      <div class="quiz-status">
        <p class="quiz-count mono">Pregunta {{ item.index + 1 }} de {{ item.total }}</p>
        @if (item.timer && !result) { <p class="quiz-count mono" aria-hidden="true">{{ seconds() }} s</p> }
      </div>
      @if (item.timer; as timer) {
        @if (!result) {
          <div class="quiz-timer" role="progressbar" aria-label="Tiempo restante" aria-valuemin="0"
            [attr.aria-valuemax]="timer.limitMs / 1000" [attr.aria-valuenow]="seconds()" [attr.aria-valuetext]="seconds() + ' segundos'">
            <span class="quiz-timer-fill" [class.quiz-timer-ending]="seconds() <= 5"
              [style.--timer-start]="timer.remainingMs / timer.limitMs" [style.--timer-step]="seconds() * 1000 / timer.limitMs"
              [style.animation-duration.ms]="timer.remainingMs" [style.animation-play-state]="answering() ? 'paused' : null"></span>
          </div>
        }
      }
      <form class="search" (submit)="$event.preventDefault(); answer(item)">
        <fieldset class="quiz-fieldset" [disabled]="!!result || answering() || leaving()">
          <legend #prompt class="quiz-prompt" tabindex="-1">{{ item.question }}</legend>
          <div class="quiz-choices">
            @for (choice of item.choices; track $index) {
              <label class="quiz-choice" [class.quiz-selected]="selected() === $index && !result"
                [class.quiz-correct]="result?.correctIndex === $index" [class.quiz-answered]="!!result">
                <input type="radio" name="quiz-option" [checked]="selected() === $index" (change)="selected.set($index)">
                <span>{{ choice }}</span>
                @if (result?.correctIndex === $index) { <small>Correcta</small> }
                @else if (result && selected() === $index) { <small>Tu respuesta</small> }
              </label>
            }
          </div>
        </fieldset>
        @if (result) {
          <div class="note quiz-explanation" role="status">
            <p><strong>{{ result.expired ? 'Se terminó el tiempo.' : result.correctIndex === selected() ? '¡Bien!' : 'Para recordar' }}</strong> {{ result.explanation }}</p>
            @if (!result.hasNext) { <p>Acertaste {{ result.correct }} de {{ item.total }}.</p> }
          </div>
          <button #advance type="button" class="primary" (click)="next(result)" [disabled]="leaving()">{{ result.hasNext ? 'Siguiente pregunta' : 'Empezar lectura' }}</button>
        } @else {
          <button type="submit" class="primary" [disabled]="selected() === null || answering() || leaving()">Responder</button>
        }
      </form>
    }
    @if (!feedback() || feedback()?.hasNext) {
      <button type="button" class="link" (click)="skip()" [disabled]="answering() || leaving()">Seguir sin repaso</button>
    }
  `,
})
export class DailyQuiz {
  readonly continueReading = output<void>();
  protected readonly question = signal<QuizQuestion | null>(null);
  protected readonly feedback = signal<QuizFeedback | null>(null);
  protected readonly selected = signal<number | null>(null);
  protected readonly loading = signal(true);
  protected readonly answering = signal(false);
  protected readonly leaving = signal(false);
  protected readonly failure = signal('');
  protected readonly seconds = signal(0);
  private readonly prompt = viewChild<ElementRef<HTMLElement>>('prompt');
  private readonly advance = viewChild<ElementRef<HTMLButtonElement>>('advance');
  private readonly retry = viewChild<ElementRef<HTMLButtonElement>>('retry');
  private readonly destroy = inject(DestroyRef);
  private readonly sounds = inject(SoundEffects);
  private request?: AbortController;
  private timer?: ReturnType<typeof setTimeout>;
  private deadline = 0;
  private rangFor = '';

  constructor() {
    this.destroy.onDestroy(() => {
      this.request?.abort();
      clearTimeout(this.timer);
    });
    void this.load();
  }

  protected async load() {
    clearTimeout(this.timer);
    this.request?.abort();
    const request = this.request = new AbortController();
    this.loading.set(true);
    this.failure.set('');
    this.feedback.set(null);
    this.selected.set(null);
    try {
      const item = await call<QuizQuestion | undefined>('POST', '/api/ai/quiz', undefined, request.signal);
      if (request.signal.aborted) return;
      if (item) this.show(item);
      else this.finish();
    } catch (error) {
      if (!request.signal.aborted) this.failure.set(messageOf(error));
    } finally {
      if (!request.signal.aborted) this.loading.set(false);
    }
  }

  protected answer(item: QuizQuestion) {
    if (item.timer && performance.now() >= this.deadline) { this.expire(item); return; }
    const choice = this.selected();
    if (choice !== null) void this.submit(item, choice);
  }

  private async submit(item: QuizQuestion, choice: number | null) {
    if (this.answering() || this.leaving() || this.feedback()) return;
    this.answering.set(true);
    clearTimeout(this.timer);
    try {
      const result = await call<QuizFeedback>('POST', '/api/ai/quiz/answer', { day: item.day, index: item.index, choice });
      if (this.destroy.destroyed) return;
      if (result.expired) {
        this.selected.set(null);
        this.ring(item);
      }
      this.feedback.set(result);
      requestAnimationFrame(() => this.advance()?.nativeElement.focus());
    } catch (error) {
      this.failure.set(messageOf(error));
      requestAnimationFrame(() => this.retry()?.nativeElement.focus());
    }
    finally { this.answering.set(false); }
  }

  protected next(result: QuizFeedback) {
    if (!result.hasNext) { this.finish(); return; }
    this.sounds.prepareQuiz();
    void this.load();
  }

  protected async skip() {
    if (this.answering() || this.leaving()) return;
    this.leaving.set(true);
    this.request?.abort();
    clearTimeout(this.timer);
    try { await call('POST', '/api/ai/quiz/skip', { day: this.question()?.day ?? null }); }
    catch { /* Si el repaso falla, la lectura sigue disponible. */ }
    if (!this.destroy.destroyed) this.continueReading.emit();
  }

  private show(item: QuizQuestion) {
    this.question.set(item);
    this.feedback.set(null);
    this.selected.set(null);
    if (item.timer) {
      this.deadline = performance.now() + item.timer.remainingMs;
      this.updateTimer(item, false);
    }
    requestAnimationFrame(() => this.prompt()?.nativeElement.focus());
  }

  private updateTimer(item: QuizQuestion, tick: boolean) {
    const remaining = this.deadline - performance.now();
    if (remaining <= 0) { this.expire(item); return; }
    this.seconds.set(Math.ceil(remaining / 1000));
    if (tick) this.sounds.quizTick(remaining <= 3_000);
    const cadence = remaining > 10_000 ? 1_000 : remaining > 3_000 ? 500 : 250;
    this.timer = setTimeout(() => this.updateTimer(item, true), Math.min(cadence, remaining));
  }

  private expire(item: QuizQuestion) {
    if (this.answering() || this.leaving() || this.feedback()) return;
    this.seconds.set(0);
    this.ring(item);
    void this.submit(item, null);
  }

  private ring(item: QuizQuestion) {
    const key = `${item.day}:${item.index}`;
    if (this.rangFor === key) return;
    this.rangFor = key;
    this.sounds.quizBell();
  }

  private finish() {
    if (this.leaving()) return;
    this.leaving.set(true);
    this.continueReading.emit();
  }
}
