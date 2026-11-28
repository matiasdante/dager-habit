import { Injectable, computed, signal } from '@angular/core';
import { Book, Me, Pause, PlantInfo, Reviews, call } from './api';

export type Tab = 'today' | 'library' | 'settings';
export type Flow = { kind: 'read'; bookId?: number } | { kind: 'review'; sessionId?: number } | null;

const dayFormat = new Intl.DateTimeFormat('es-AR', { day: 'numeric', month: 'short', timeZone: 'UTC' });

export function addDays(day: string, count: number): string {
  const date = new Date(day + 'T00:00:00Z');
  date.setUTCDate(date.getUTCDate() + count);
  return date.toISOString().slice(0, 10);
}

/** Fecha corta ("26 nov") sin correrla por la zona horaria: el servidor ya la entrega como día local. */
export const shortDay = (day: string) => dayFormat.format(new Date(day + 'T00:00:00Z')).replace('.', '');

@Injectable({ providedIn: 'root' })
export class Store {
  readonly tab = signal<Tab>('today');
  readonly flow = signal<Flow>(null);
  readonly me = signal<Me | null>(null);
  readonly books = signal<Book[]>([]);
  readonly plant = signal<PlantInfo | null>(null);
  readonly reviews = signal<Reviews | null>(null);
  readonly pauses = signal<Pause[]>([]);
  readonly loaded = signal(false);
  readonly failed = signal('');

  /** Libro para leer ahora: el que tenga páginas pendientes y se haya cargado último. */
  readonly activeBook = computed(() => this.books().find(book =>
    !book.archived && (book.totalPages === null || (book.page ?? 0) < book.totalPages)) ?? null);

  async refresh() {
    try {
      const [me, books, plant, reviews, pauses] = await Promise.all([
        call<Me>('GET', '/api/me'), call<Book[]>('GET', '/api/books'), call<PlantInfo>('GET', '/api/plant'),
        call<Reviews>('GET', '/api/reviews'), call<Pause[]>('GET', '/api/pauses'),
      ]);
      this.me.set(me); this.books.set(books); this.plant.set(plant); this.reviews.set(reviews); this.pauses.set(pauses);
      this.failed.set('');
    } catch {
      this.failed.set('No pude cargar tus datos. Revisá la conexión y probá de nuevo.');
    }
    this.loaded.set(true);
  }

  /** En el primer uso la zona queda en UTC: se toma la del dispositivo para que los días cierren a la hora de la persona. */
  async adoptDeviceZone() {
    const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (this.me()?.timeZone === 'UTC' && zone && zone !== 'UTC') {
      try {
        await call('PUT', '/api/me/time-zone', { timeZone: zone });
        await this.refresh();
      } catch { /* si el servidor no la reconoce se queda en UTC y se puede cambiar en Ajustes */ }
    }
  }

  go(tab: Tab) { this.flow.set(null); this.tab.set(tab); }
  open(flow: Flow) { this.flow.set(flow); }

  async close() {
    this.flow.set(null);
    await this.refresh();
  }
}
