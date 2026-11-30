import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { PlantView } from './plant';
import { Store, addDays, shortDay } from './store';

const GAPS = [2, 3, 5, 7];
const dateFormat = new Intl.DateTimeFormat('es-AR', { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'UTC' });

@Component({
  selector: 'app-today',
  imports: [PlantView],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (store.plant(); as plant) {
      <section id="hoy" class="workspace-page" aria-labelledby="today-title">
          <header class="page-heading">
            <h1 id="today-title">Hoy</h1>
            @if (store.reviews(); as reviews) {
              <time [attr.datetime]="reviews.today">{{ date() }}</time>
            }
          </header>
      <div class="today">
        <section class="ficha today-intro" aria-labelledby="today-task-title">
          <div class="today-task">
            @if (reviewsDue(); as count) {
              <h2 id="today-task-title" class="label">{{ count === 1 ? 'Tenés un repaso' : 'Tenés ' + count + ' repasos' }}</h2>
              <p>Intentá recordar lo que leíste antes de ver tu nota.</p>
            } @else if (store.activeBook()) {
              <h2 id="today-task-title" class="label">{{ plant.todayDone ? 'Ya cumpliste por hoy' : 'Seguí con tu lectura' }}</h2>
              <p>{{ upcoming() || 'Cuando termines, anotá lo que recordás.' }}</p>
            } @else {
              <h2 id="today-task-title" class="label">Empezá con un libro</h2>
              <p>Después de leer, anotá lo que recordás. Acá vas a ver cuándo repasarlo.</p>
            }
            @if (plant.paused) { <p class="note">Tu planta está en pausa hasta que vuelvas.</p> }
          </div>
          <div class="today-actions">
            <button type="button" class="primary" (click)="main()">{{ label() }}</button>
            @if (store.draft() && reviewsDue()) {
              <button type="button" class="link" (click)="resumeDraft()">Retomar volcado</button>
            } @else if (reviewsDue() && store.activeBook()) {
              <button type="button" class="link" (click)="read()">Leer ahora</button>
            }
          </div>
        </section>

        <section class="ficha plant-card" aria-labelledby="plant-title">
          <h2 id="plant-title" class="label">Tu planta</h2>
          <app-plant [plant]="plant" [todayDone]="plant.todayDone" [bonusToday]="plant.bonusToday" />
          <div class="plant-balance">
            <p><span>Abono disponible</span><strong class="mono">{{ plant.fertilizer ?? 0 }} de 3</strong></p>
            <p class="hint">{{ plant.fertilizer ? 'Protege tu planta automáticamente si faltás un día.' : 'Ganás abono con más de 2 horas de lectura libre.' }}</p>
            @if (plant.bonusToday) { <p class="note">Hoy sumás dos días de crecimiento.</p> }
          </div>
        </section>

        @if (rows().length) {
          <section class="ficha today-calendar" aria-labelledby="calendar-title">
            <h2 id="calendar-title" class="label">Calendario de repasos</h2>
            <p class="calendar-book">{{ featured()?.bookTitle }}</p>
            <ol class="rows">
              @for (row of rows(); track row.gap) {
                <li>
                  <span class="mono">+{{ row.gap }} días @if (row.date) { <time [attr.datetime]="row.date">{{ day(row.date) }}</time> }</span>
                  @switch (row.state) {
                    @case ('sealed') { <span class="stamp" [style.--tilt.deg]="row.tilt">Sellado</span> }
                    @case ('pending') { <span class="stamp pending" [style.--tilt.deg]="row.tilt">Pendiente</span> }
                    @default { <span class="hint">Programado</span> }
                  }
                </li>
              }
            </ol>
          </section>
        }
      </div>
      </section>
    }
  `,
})
export class Today {
  protected readonly store = inject(Store);
  protected readonly day = shortDay;
  protected readonly date = computed(() => {
    const today = this.store.reviews()?.today;
    return today ? dateFormat.format(new Date(today + 'T00:00:00Z')) : '';
  });

  protected readonly reviewsDue = computed(() => this.store.reviews()?.due.length ?? 0);
  protected readonly featured = computed(() => {
    const reviews = this.store.reviews();
    return reviews?.due[0] ?? reviews?.upcoming[0] ?? null;
  });
  protected readonly upcoming = computed(() => {
    const date = this.store.reviews()?.upcoming[0]?.dueOn;
    return date ? `Tu próximo repaso es el ${shortDay(date)}.` : '';
  });

  protected readonly rows = computed(() => {
    const item = this.featured();
    if (!item) return [];
    const due = item.dueOn;
    return GAPS.map((gap, index) => {
      const ahead = GAPS.slice(item.stage + 1, index + 1).reduce((sum, value) => sum + value, 0);
      const date = index < item.stage ? '' : index === item.stage ? due : addDays(due, ahead);
      const state = index < item.stage ? 'sealed' : index === item.stage ? 'pending' : 'empty';
      return { gap, date, state, tilt: (index % 2 ? 2 : -3) };
    });
  });

  protected readonly label = computed(() => {
    const due = this.store.reviews()?.due ?? [];
    if (due.length) return `Repasar "${due[0].bookTitle}"`;
    if (this.store.draft()) return 'Retomar volcado';
    const book = this.store.activeBook();
    return book ? `Leer "${book.title}"` : 'Agregar un libro';
  });

  protected main() {
    const due = this.store.reviews()?.due ?? [];
    if (due.length) this.store.open({ kind: 'review', sessionId: due[0].sessionId });
    else if (this.store.draft()) this.resumeDraft();
    else if (this.store.activeBook()) this.read();
    else this.store.go('library');
  }

  protected read() { this.store.open({ kind: 'read', bookId: this.store.activeBook()?.id }); }
  protected resumeDraft() { this.store.open({ kind: 'read' }); }
}
