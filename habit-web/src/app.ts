import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, OnInit, afterRenderEffect, computed, inject, signal, viewChild } from '@angular/core';
import { Library } from './library';
import { Login } from './login';
import { Read } from './read';
import { Review } from './review';
import { Settings } from './settings';
import { Store, TAB_LINKS, Tab } from './store';
import { Today } from './today';

@Component({
  selector: 'app-root',
  imports: [Library, Login, Read, Review, Settings, Today],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:popstate)': 'store.restoreTab()', '(window:keydown.escape)': 'finishIntro()', '(focusin)': 'finishIntro()' },
  template: `
    @if (intro(); as mode) {
      <div class="launch-intro" [class.launch-login]="mode === 'login'" aria-hidden="true"
        (animationend)="onIntroAnimation($event)" (animationcancel)="onIntroAnimation($event)">
        <p class="launch-wordmark" translate="no">
          @for (line of introLines; track line.offset) {
            <span class="launch-line">@for (letter of line.letters; track $index) {
              <span class="launch-letter" [style.--letter-index]="line.offset + $index">{{ letter }}</span>
            }</span>
          }
        </p>
      </div>
    }
    <a class="skip-link" href="#main" (click)="skip($event)">Ir al contenido</a>
    <header class="bar">
      <div class="bar-inner wrap">
        <p class="wordmark" translate="no">
          <img src="/icons/icon-192.png" width="36" height="36" alt="">
          The Dager Habit
        </p>
        @if (store.plant()?.paused && !store.flow() && !signedOut()) {
          <a class="pause-link" [href]="links.settings" (click)="navigate($event, 'settings')">En pausa</a>
        }
        @if (store.loaded() && !signedOut() && !store.flow() && !store.failed()) {
          <nav class="tabs" aria-label="Secciones">
            @for (tab of tabs; track tab.id) {
              <a [href]="links[tab.id]" [attr.aria-current]="store.tab() === tab.id ? 'page' : null"
                (click)="navigate($event, tab.id)">
                <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.65" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                  @switch (tab.id) {
                    @case ('today') { <path d="M5 4h14v16H5zM8 8h8M8 12h8m-8 4h4" /> }
                    @case ('library') { <path d="M4 5h4v14H4zM8 5h4v14H8zM14 6l4-1 3 13-4 1z" /> }
                    @case ('settings') { <path d="M4 6h16M4 12h16M4 18h16" /><path d="M8 4v4m8 2v4m-6 2v4" stroke-width="3" /> }
                  }
                </svg>
                {{ tab.label }}
              </a>
            }
          </nav>
        }
      </div>
    </header>
    <main #content id="main" class="wrap" tabindex="-1">
      @if (store.failed()) {
        <div class="ficha"><h1 class="rule">Sin conexión</h1><p class="error" role="alert">{{ store.failed() }}</p>
          <button type="button" class="primary" (click)="retry()">Reintentar</button></div>
      } @else if (!store.loaded()) {
        <div class="ficha"><p class="hint" role="status">Abriendo tu ficha...</p></div>
      } @else if (signedOut()) {
        <app-login class="screen" (authenticated)="enterApp()" />
      } @else if (store.flow(); as flow) {
        @if (flow.kind === 'read') { <app-read class="screen" /> } @else { <app-review class="screen" /> }
      } @else {
        @switch (store.tab()) {
          @case ('today') { <app-today class="screen tab-screen" /> }
          @case ('library') { <app-library class="screen tab-screen" /> }
          @case ('settings') { <app-settings class="screen tab-screen" /> }
        }
      }
    </main>
  `,
})
export class App implements OnInit {
  protected readonly store = inject(Store);
  protected readonly intro = signal<'startup' | 'login' | null>(null);
  protected readonly introLines = [
    { letters: [...'THE DAGER'], offset: 0 },
    { letters: [...'HABIT'], offset: 'THE DAGER'.length },
  ];
  protected readonly signedOut = computed(() => !this.store.auth()?.signedIn);
  protected readonly links = TAB_LINKS;
  protected readonly tabs: { id: Tab; label: string }[] = [
    { id: 'today', label: 'Hoy' }, { id: 'library', label: 'Biblioteca' }, { id: 'settings', label: 'Ajustes' },
  ];
  private readonly content = viewChild.required<ElementRef<HTMLElement>>('content');
  private readonly screen = computed(() => {
    if (this.store.failed()) return 'Sin conexión';
    if (!this.store.loaded()) return '';
    if (this.signedOut()) return 'Ingresar';
    const flow = this.store.flow();
    if (flow) return flow.kind === 'read' ? 'Leer' : 'Repaso';
    return this.tabs.find(tab => tab.id === this.store.tab())?.label ?? '';
  });
  private previousScreen = '';
  private introTimeout?: number;

  constructor() {
    this.playIntro('startup');
    inject(DestroyRef).onDestroy(() => window.clearTimeout(this.introTimeout));
    afterRenderEffect(() => {
      const screen = this.screen();
      document.title = screen ? `${screen} | The Dager Habit` : 'The Dager Habit';
      if (this.intro() || !screen) return;
      if (this.previousScreen && this.previousScreen !== screen) this.focusContent();
      this.previousScreen = screen;
    });
  }

  protected navigate(event: MouseEvent, tab: Tab) {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    this.store.go(tab);
  }

  protected skip(event: MouseEvent) {
    event.preventDefault();
    this.focusContent();
  }

  protected retry() { return this.store.auth()?.signedIn ? this.store.refresh() : this.store.start(); }

  protected enterApp() {
    this.playIntro('login');
    this.store.go('today');
    return this.store.start();
  }

  private playIntro(mode: 'startup' | 'login') {
    if (!window.matchMedia('(prefers-reduced-motion: no-preference)').matches) return;
    window.clearTimeout(this.introTimeout);
    this.intro.set(mode);
    this.introTimeout = window.setTimeout(() => this.finishIntro(), mode === 'login' ? 750 : 2000);
  }

  protected onIntroAnimation(event: AnimationEvent) {
    if (event.target === event.currentTarget && event.animationName === 'launch-reveal') this.finishIntro();
  }

  protected finishIntro() {
    if (!this.intro()) return;
    window.clearTimeout(this.introTimeout);
    this.intro.set(null);
  }

  private focusContent() {
    this.content().nativeElement.focus({ preventScroll: true });
    window.scrollTo({ top: 0 });
  }

  ngOnInit() { return this.store.start(); }
}
