import { ChangeDetectionStrategy, Component, ElementRef, afterRenderEffect, inject, signal, viewChild } from '@angular/core';
import { SessionDetail, call, messageOf } from './api';
import { ActivitySeal } from './activity-seal';
import { SoundEffects } from './sound-effects';
import { Store, shortDay } from './store';

type Step = 'ask' | 'compare' | 'done';

@Component({
  selector: 'app-review',
  imports: [ActivitySeal],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ficha" aria-labelledby="review-title">
      <h1 #title id="review-title" class="rule" tabindex="-1">{{ step() === 'done' ? 'Repaso guardado' : step() === 'compare' ? 'Tu volcado' : 'Repaso' }}</h1>
      @if (session(); as item) {
        @switch (step()) {
          @case ('ask') {
            <p class="question">¿Qué recordás de lo que leíste el <strong class="mono">{{ day(item.readOn) }}</strong> de "{{ item.bookTitle }}"?</p>
            <label class="field">Tu respuesta (opcional, no se guarda)
              <textarea rows="6" placeholder="Escribila o dictala con el micrófono del teclado."></textarea>
            </label>
            <button type="button" class="primary" (click)="step.set('compare')">Ver mi volcado</button>
          }
          @case ('compare') {
            <p class="hint">Esto escribiste ese día:</p>
            <blockquote class="recall">{{ item.recall }}</blockquote>
            <p class="question">¿Cómo te fue?</p>
            @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
            <div class="pair">
              <button type="button" class="primary" (click)="answer(true)" [disabled]="busy()">Lo recordaba</button>
              <button type="button" class="secondary" (click)="answer(false)" [disabled]="busy()">Me costó</button>
            </div>
          }
          @case ('done') {
            <app-activity-seal [activityId]="activityId()" [tilt]="3" />
            @if (next()) { <p>Próximo repaso: <strong class="mono">{{ next() }}</strong>.</p> }
            @else { <p>Completaste el calendario de repasos de este libro.</p> }
            <button type="button" class="primary" (click)="store.close()">Volver a Hoy</button>
          }
        }
      } @else if (error()) {
        <p class="error" role="alert">{{ error() }}</p>
      } @else {
        <p class="hint" role="status">Buscando tu repaso...</p>
      }
      @if (step() !== 'done') { <button type="button" class="link" (click)="store.close()">Cancelar</button> }
    </section>
  `,
})
export class Review {
  protected readonly store = inject(Store);
  protected readonly step = signal<Step>('ask');
  protected readonly session = signal<SessionDetail | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly next = signal('');
  protected readonly activityId = signal<number | null>(null);
  private readonly sounds = inject(SoundEffects);
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');

  constructor() {
    afterRenderEffect(() => {
      if (this.step() !== 'ask') this.title().nativeElement.focus();
    });
    const flow = this.store.flow();
    const id = flow?.kind === 'review' ? flow.sessionId : undefined;
    if (!id) { this.error.set('No hay un repaso para hacer.'); return; }
    call<SessionDetail>('GET', `/api/sessions/${id}`).then(item => this.session.set(item), error => this.error.set(messageOf(error)));
  }

  protected day(value: string) { return shortDay(value); }

  protected async answer(remembered: boolean) {
    const item = this.session();
    if (!item) return;
    this.sounds.prepare(true);
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await call<{ dueOn: string | null; activityId?: number }>('POST', `/api/sessions/${item.id}/review`, { remembered });
      this.next.set(result.dueOn ? shortDay(result.dueOn) : '');
      this.activityId.set(result.activityId ?? null);
      this.step.set('done');
    } catch (error) {
      this.error.set(messageOf(error));
    }
    this.busy.set(false);
  }
}
