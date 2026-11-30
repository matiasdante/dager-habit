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
    const context = this.unlock();
    if (!context) return;
    void this.clip('stamp', context).catch(() => undefined);
    if (water) void this.clip('water', context).catch(() => undefined);
  }

  prepareQuiz() { this.unlock(); }

  quizTick(urgent: boolean) { this.tone(urgent ? 980 : 740, 0.055, 0.048, 'triangle'); }

  quizBell() {
    this.tone(660, 0.7, 0.11);
    this.tone(990, 0.48, 0.055);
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

  private unlock() {
    if (!this.enabled() || typeof AudioContext !== 'function') return;
    try {
      const context = this.context ??= new AudioContext();
      if (context.state !== 'running') void context.resume().catch(() => undefined);
      return context;
    } catch { return undefined; }
  }

  private tone(frequency: number, duration: number, volume: number, waveform: OscillatorType = 'sine') {
    const context = this.context;
    if (!this.enabled() || context?.state !== 'running') return;
    const start = context.currentTime;
    const oscillator = context.createOscillator();
    const gain = context.createGain();
    oscillator.type = waveform;
    oscillator.frequency.value = frequency;
    gain.gain.setValueAtTime(0.001, start);
    gain.gain.exponentialRampToValueAtTime(volume, start + 0.006);
    gain.gain.exponentialRampToValueAtTime(0.001, start + duration);
    oscillator.connect(gain).connect(context.destination);
    oscillator.onended = () => { oscillator.disconnect(); gain.disconnect(); };
    oscillator.start(start);
    oscillator.stop(start + duration);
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
