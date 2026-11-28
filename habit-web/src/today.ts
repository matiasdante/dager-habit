import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { PlantView } from './plant';
import { Store, addDays, shortDay } from './store';

const GAPS = [2, 3, 5, 7];

@Component({
  selector: 'app-today',
  imports: [PlantView],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (store.plant(); as plant) {
      <section class="ficha" aria-labelledby="today-title">
        <h1 id="today-title" class="rule">Fecha de vencimiento</h1>
        @if (store.pauses().length && plant.paused) {
          <p class="note">En pausa. Tu planta espera sin marchitarse.</p>
        }
        <app-plant [plant]="plant" />

        @if (rows().length) {
          <ol class="rows" aria-label="Calendario de repasos">
            @for (row of rows(); track row.gap) {
              <li>
                <span class="mono">+{{ row.gap }} días{{ row.date ? ' · ' + row.date : '' }}</span>
                @switch (row.state) {
                  @case ('sealed') { <span class="stamp" [style.--tilt.deg]="row.tilt">Sellado</span> }
                  @case ('pending') { <span class="stamp pending" [style.--tilt.deg]="row.tilt">Pendiente</span> }
                  @default { <span class="slot" aria-hidden="true"></span> }
                }
              </li>
            }
          </ol>
        } @else {
          <p class="hint">Cuando leas y escribas tu volcado, acá aparece el calendario de repasos.</p>
        }

        <button type="button" class="primary" (click)="main()">{{ label() }} <span aria-hidden="true">→</span></button>
        @if (reviewsDue() && store.activeBook()) {
          <button type="button" class="link" (click)="read()">Leer ahora</button>
        }
      </section>
    }
  `,
})
export class Today {
  protected readonly store = inject(Store);

  protected readonly reviewsDue = computed(() => this.store.reviews()?.due.length ?? 0);
  private readonly featured = computed(() => {
    const reviews = this.store.reviews();
    return reviews?.due[0] ?? reviews?.upcoming[0] ?? null;
  });

  protected readonly rows = computed(() => {
    const item = this.featured();
    if (!item) return [];
    const due = item.dueOn;
    return GAPS.map((gap, index) => {
      const ahead = GAPS.slice(item.stage + 1, index + 1).reduce((sum, value) => sum + value, 0);
      const date = index < item.stage ? '' : shortDay(index === item.stage ? due : addDays(due, ahead));
      const state = index < item.stage ? 'sealed' : index === item.stage ? 'pending' : 'empty';
      return { gap, date, state, tilt: (index % 2 ? 2 : -3) };
    });
  });

  protected readonly label = computed(() => {
    const due = this.store.reviews()?.due ?? [];
    if (due.length) return `Repasar «${due[0].bookTitle}»`;
    const book = this.store.activeBook();
    return book ? `Leer «${book.title}»` : 'Agregar un libro';
  });

  protected main() {
    const due = this.store.reviews()?.due ?? [];
    if (due.length) this.store.open({ kind: 'review', sessionId: due[0].sessionId });
    else if (this.store.activeBook()) this.read();
    else this.store.go('library');
  }

  protected read() { this.store.open({ kind: 'read', bookId: this.store.activeBook()?.id }); }
}
