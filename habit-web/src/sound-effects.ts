import { Injectable, signal } from '@angular/core';

const FILES = { stamp: '/media/reading-stamp.mp3', water: '/media/plant-watering.mp3' };
const PREFERENCE = 'habit-sound-effects';
type Effect = keyof typeof FILES;

@Injectable({ providedIn: 'root' })
export class SoundEffects {
  private readonly allowed = signal(this.readPreference());
  readonly enabled = this.allowed.asReadonly();
  private context?: AudioContext;
  private readonly clips: Partial<Record<Effect, Promise<AudioBuffer>>> = {};

  setEnabled(enabled: boolean) {
    this.allowed.set(enabled);
    try { localStorage.setItem(PREFERENCE, enabled ? 'on' : 'off'); } catch { /* Disponible durante esta visita. */ }
  }

  prepare(water: boolean) {
    if (!this.enabled() || typeof AudioContext !== 'function') return;
    try {
      const context = this.context ??= new AudioContext();
      if (context.state !== 'running') void context.resume().catch(() => undefined);
      void this.clip('stamp', context).catch(() => undefined);
      if (water) void this.clip('water', context).catch(() => undefined);
    } catch { /* El sello sigue siendo visible si el audio no está disponible. */ }
  }

  async play(effect: Effect, signal: AbortSignal) {
    const context = this.context;
    if (!context || !this.enabled() || signal.aborted) return;
    const startedAt = performance.now();
    try {
      const buffer = await this.clip(effect, context);
      if (context.state !== 'running' || !this.enabled() || signal.aborted || performance.now() - startedAt > 150) return;
      const source = context.createBufferSource();
      source.buffer = buffer;
      source.connect(context.destination);
      const stop = () => source.stop();
      signal.addEventListener('abort', stop, { once: true });
      source.onended = () => {
        signal.removeEventListener('abort', stop);
        source.disconnect();
      };
      source.start();
    } catch { /* Reproducir un efecto es opcional. */ }
  }

  private clip(effect: Effect, context: AudioContext) {
    return this.clips[effect] ??= fetch(FILES[effect]).then(response => {
      if (!response.ok) throw new Error('Sound effect unavailable');
      return response.arrayBuffer();
    }).then(data => context.decodeAudioData(data)).catch(error => {
      delete this.clips[effect];
      throw error;
    });
  }

  private readPreference() {
    try { return localStorage.getItem(PREFERENCE) !== 'off'; } catch { return true; }
  }
}
