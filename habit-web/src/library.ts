import { ChangeDetectionStrategy, Component, ElementRef, OnDestroy, inject, signal, viewChild } from '@angular/core';
import { ApiError, Book, BookHit, call, messageOf } from './api';
import { Store } from './store';

interface Detector { detect(source: HTMLVideoElement): Promise<{ rawValue: string }[]> }
declare const BarcodeDetector: (new (options: { formats: string[] }) => Detector) | undefined;

@Component({
  selector: 'app-library',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section id="biblioteca" class="workspace-page" aria-labelledby="library-title">
      <header class="page-heading"><h1 id="library-title">Biblioteca</h1></header>
      <div class="ficha library-card">
      <form class="search" (submit)="$event.preventDefault(); search()" aria-label="Buscar libros">
        <label class="field">Título, autor o ISBN
          <input #query type="search" enterkeyhint="search" autocomplete="off" maxlength="120" [value]="text()"
            (input)="text.set(query.value)" placeholder="Por ejemplo: Ficciones">
        </label>
        <div class="pair">
          <button type="submit" class="primary" [disabled]="busy() || text().trim().length < 2">Buscar</button>
          <button type="button" class="secondary" (click)="scan()">Escanear ISBN</button>
        </div>
      </form>
      @if (searching()) { <p class="hint" role="status">Buscando libros...</p> }

      @if (scanning()) {
        <div class="scanner">
          <video #video playsinline muted aria-label="Cámara para leer el código de barras"></video>
          <p class="hint">Apuntá al código de barras de la contratapa.</p>
          <button type="button" class="link" (click)="stopScan()">Cerrar cámara</button>
        </div>
      }
      @if (scanMessage()) { <p class="note" role="status">{{ scanMessage() }}</p> }
      @if (message()) { <p [class]="failed() ? 'error' : 'note'" [attr.role]="failed() ? 'alert' : 'status'">{{ message() }}</p> }

      @if (hits(); as found) {
        <h2 class="label">Resultados</h2>
        <ul class="books">
          @for (hit of found; track $index) {
            <li>
              @if (hit.coverUrl) { <img [src]="hit.coverUrl" alt="" width="44" height="64" loading="lazy" decoding="async" referrerpolicy="no-referrer"> }
              @else { <span class="cover blank" aria-hidden="true"></span> }
              <span class="meta"><strong>{{ hit.title }}</strong><span>{{ hit.author }}{{ hit.totalPages ? ', ' + hit.totalPages + ' págs.' : '' }}</span></span>
              <button type="button" class="secondary add" [attr.aria-label]="'Agregar ' + hit.title" (click)="add(hit)" [disabled]="busy()">Agregar</button>
            </li>
          } @empty {
            <li class="empty">No encontré ese libro. Probá con el autor o el ISBN, o agregalo con el título.</li>
          }
        </ul>
      }

      @if (text().trim().length >= 2) {
        <button type="button" class="link" (click)="addManual()" [disabled]="busy()">Agregar "{{ text().trim() }}" igual</button>
      }

      <h2 class="label">Tus libros</h2>
      <ul class="books">
        @for (book of shown(); track book.id) {
          <li [class.open]="editing()?.id === book.id">
            @if (book.hasCover) { <img [src]="'/api/books/' + book.id + '/cover'" alt="" width="44" height="64" loading="lazy" decoding="async"> }
            @else { <span class="cover blank" aria-hidden="true"></span> }
            <span class="meta"><strong>{{ book.title }}</strong>
              <span>{{ book.author }}</span>
              <span class="mono">{{ progress(book) }}</span></span>
            <button type="button" class="secondary add" (click)="edit(book)" [attr.aria-label]="'Editar ' + book.title"
              [attr.aria-expanded]="editing()?.id === book.id">Editar</button>
            @if (editing()?.id === book.id) {
              <form class="edit" #form (submit)="$event.preventDefault(); save(book, form)">
                <label class="field small">Página en la que vas
                  <input name="page" type="number" inputmode="numeric" min="0" [max]="book.totalPages ?? 100000" [value]="book.page ?? ''">
                </label>
                @if (!book.totalPages) {
                  <label class="field small">Total de páginas
                    <input name="total" type="number" inputmode="numeric" min="1">
                  </label>
                }
                <div class="pair">
                  <button type="submit" class="primary">Guardar</button>
                  <button type="button" class="secondary" (click)="archive(book)">{{ book.archived ? 'Restaurar' : 'Archivar' }}</button>
                </div>
              </form>
            }
          </li>
        } @empty {
          <li class="empty">{{ showArchived() ? 'No tenés libros archivados.' : 'Todavía no agregaste libros. Buscá uno arriba.' }}</li>
        }
      </ul>
      <button type="button" class="link" (click)="toggleArchived()">{{ showArchived() ? 'Ver los activos' : 'Ver archivados' }}</button>
      </div>
    </section>
  `,
})
export class Library implements OnDestroy {
  protected readonly store = inject(Store);
  protected readonly text = signal('');
  protected readonly hits = signal<BookHit[] | null>(null);
  protected readonly searching = signal(false);
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly failed = signal(false);
  protected readonly scanning = signal(false);
  protected readonly scanMessage = signal('');
  protected readonly editing = signal<Book | null>(null);
  protected readonly showArchived = signal(false);
  protected readonly shown = signal<Book[]>([]);
  private readonly video = viewChild<ElementRef<HTMLVideoElement>>('video');
  private readonly query = viewChild<ElementRef<HTMLInputElement>>('query');
  private stream: MediaStream | null = null;
  private loop: ReturnType<typeof setInterval> | undefined;

  constructor() { this.reload(); }

  ngOnDestroy() { this.stopScan(); }

  protected progress(book: Book) {
    if (book.metadataStatus === 'Pending' && !book.totalPages) return 'Buscando sus datos...';
    return book.totalPages ? `pág. ${book.page ?? 0} de ${book.totalPages}` : `pág. ${book.page ?? 0}`;
  }

  private async reload() {
    try {
      this.shown.set(await call<Book[]>('GET', `/api/books?archived=${this.showArchived()}`));
      if (!this.showArchived()) this.store.books.set(this.shown());
    } catch (error) { this.notify(messageOf(error), true); }
  }

  private notify(text: string, failed = false) { this.message.set(text); this.failed.set(failed); }

  protected async search() {
    const query = this.text().trim();
    if (this.busy() || query.length < 2) return;
    this.busy.set(true);
    this.searching.set(true);
    this.notify('');
    this.hits.set(null);
    try {
      const hits = await call<BookHit[]>('GET', '/api/books/search?q=' + encodeURIComponent(query));
      this.hits.set(hits);
      this.notify(hits.length === 1 ? 'Encontré un libro.' : hits.length ? `Encontré ${hits.length} libros.` : 'Sin resultados.');
    } catch (error) { this.notify(messageOf(error), true); }
    this.searching.set(false);
    this.busy.set(false);
  }

  protected add(hit: BookHit) { return this.create({ ...hit }); }
  protected addManual() { return this.create({ title: this.text().trim() }); }

  private async create(body: Partial<BookHit>) {
    this.busy.set(true);
    this.notify('');
    try {
      const book = await call<Book>('POST', '/api/books', body);
      this.notify(`Agregué "${book.title}".`);
      this.hits.set(null); this.text.set('');
      this.query()?.nativeElement.focus({ preventScroll: true });
      await this.reload();
      await this.store.refresh();
    } catch (error) {
      if (error instanceof ApiError && error.status === 409) this.notify('Ya tenías ese libro.');
      else this.notify(messageOf(error), true);
    }
    this.busy.set(false);
  }

  protected edit(book: Book) { this.editing.set(this.editing()?.id === book.id ? null : book); }

  protected async save(book: Book, form: HTMLElement) {
    const value = (name: string) => form.querySelector<HTMLInputElement>(`[name=${name}]`)?.value ?? '';
    const page = value('page');
    const total = value('total');
    this.notify('');
    try {
      await call('PATCH', `/api/books/${book.id}`, {
        page: page === '' ? null : Number(page), totalPages: total ? Number(total) : null,
      });
      this.editing.set(null);
      await this.reload();
      await this.store.refresh();
    } catch (error) { this.notify(messageOf(error), true); }
  }

  protected async archive(book: Book) {
    try {
      await call('PATCH', `/api/books/${book.id}`, { archived: !book.archived });
      this.editing.set(null);
      await this.reload();
      await this.store.refresh();
    } catch (error) { this.notify(messageOf(error), true); }
  }

  protected toggleArchived() { this.showArchived.update(value => !value); this.editing.set(null); this.reload(); }

  /** BarcodeDetector no existe en todos los navegadores: sin él queda el ISBN escrito a mano. */
  protected async scan() {
    this.scanMessage.set('');
    if (typeof BarcodeDetector === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      this.scanMessage.set('Este navegador no lee códigos de barras. Escribí el ISBN en el buscador.');
      return;
    }
    try {
      this.stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' } });
    } catch {
      this.scanMessage.set('No pude usar la cámara. Revisá el permiso o escribí el ISBN.');
      return;
    }
    this.scanning.set(true);
    queueMicrotask(() => this.startLoop());
  }

  private startLoop() {
    const element = this.video()?.nativeElement;
    if (!element || !this.stream || typeof BarcodeDetector === 'undefined') return;
    const detector = new BarcodeDetector({ formats: ['ean_13'] });
    element.srcObject = this.stream;
    element.play().catch(() => undefined);
    this.loop = setInterval(async () => {
      const [code] = await detector.detect(element).catch(() => []);
      if (code && /^97[89]\d{10}$/.test(code.rawValue)) {
        this.stopScan();
        this.text.set(code.rawValue);
        await this.search();
      }
    }, 300);
  }

  protected stopScan() {
    clearInterval(this.loop);
    this.stream?.getTracks().forEach(track => track.stop());
    this.stream = null;
    this.scanning.set(false);
  }
}
