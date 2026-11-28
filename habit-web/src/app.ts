import { ChangeDetectionStrategy, Component, OnInit, inject } from '@angular/core';
import { Library } from './library';
import { Login } from './login';
import { Read } from './read';
import { Review } from './review';
import { Settings } from './settings';
import { Store, Tab } from './store';
import { Today } from './today';

@Component({
  selector: 'app-root',
  imports: [Library, Login, Read, Review, Settings, Today],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <header class="bar">
      <p class="wordmark">The Dager Habit</p>
      <button type="button" class="pill" (click)="store.go('settings')">{{ store.plant()?.paused ? 'En pausa' : 'Pausa' }}</button>
    </header>
    <main id="main">
      @if (store.failed()) {
        <div class="ficha"><p class="error" role="alert">{{ store.failed() }}</p>
          <button type="button" class="primary" (click)="store.refresh()">Reintentar</button></div>
      } @else if (!store.loaded()) {
        <div class="ficha"><p class="hint">Abriendo tu ficha...</p></div>
      } @else if (store.auth()?.enabled && !store.auth()?.signedIn) {
        <app-login />
      } @else if (store.flow(); as flow) {
        @if (flow.kind === 'read') { <app-read /> } @else { <app-review /> }
      } @else {
        @switch (store.tab()) {
          @case ('today') { <app-today /> }
          @case ('library') { <app-library /> }
          @case ('settings') { <app-settings /> }
        }
      }
    </main>
    @if (store.auth()?.signedIn || !store.auth()?.enabled) {
    <nav class="tabs" aria-label="Secciones">
      @for (tab of tabs; track tab.id) {
        <button type="button" [class.active]="store.tab() === tab.id && !store.flow()"
          [attr.aria-current]="store.tab() === tab.id && !store.flow() ? 'page' : null" (click)="store.go(tab.id)">{{ tab.label }}</button>
      }
    </nav>
    }
  `,
})
export class App implements OnInit {
  protected readonly store = inject(Store);
  protected readonly tabs: { id: Tab; label: string }[] = [
    { id: 'today', label: 'Hoy' }, { id: 'library', label: 'Biblioteca' }, { id: 'settings', label: 'Ajustes' },
  ];

  ngOnInit() { return this.store.start(); }
}
