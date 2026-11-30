import { ChangeDetectionStrategy, Component, DestroyRef, afterNextRender, inject, input, signal } from '@angular/core';
import { PlantInfo, PlantState, call } from './api';
import { PlantView } from './plant';
import { SoundEffects } from './sound-effects';

const STAMP_MS = 180;
const GROWTH_MS = 680;

@Component({
  selector: 'app-activity-seal',
  imports: [PlantView],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="stamp big" [style.--tilt.deg]="tilt()" [style.--stamp-duration.ms]="stampDuration">Sellado</div>
    @if (plant(); as preview) {
      <app-plant [plant]="preview" [compact]="true" [watering]="watering()" [grown]="grown()" />
    }
    @if (fertilizer() !== null) {
      <p class="reading-fertilizer" role="status"><strong>Ganaste 1 abono</strong><span>{{ fertilizer() }} de 3 disponibles</span></p>
    }
  `,
})
export class ActivitySeal {
  readonly activityId = input<number | null>(null);
  readonly tilt = input(-3);
  protected readonly stampDuration = STAMP_MS;
  protected readonly plant = signal<PlantState | null>(null);
  protected readonly watering = signal(false);
  protected readonly grown = signal(false);
  protected readonly fertilizer = signal<number | null>(null);
  private readonly sounds = inject(SoundEffects);
  private readonly lifecycle = new AbortController();
  private growthTimer?: number;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.lifecycle.abort();
      window.clearTimeout(this.growthTimer);
    });
    afterNextRender(() => { void this.reveal(); });
  }

  private async reveal() {
    const signal = this.lifecycle.signal;
    void this.sounds.play('stamp', signal);
    const id = this.activityId();
    if (!id) return;

    const [plant] = await Promise.all([
      call<PlantInfo>('GET', `/api/plant?wateredBy=${id}`).catch(() => null),
      new Promise(resolve => window.setTimeout(resolve, STAMP_MS)),
    ]);
    if (!plant || signal.aborted) return;
    const showFertilizer = () => { if (plant.fertilizerEarned) this.fertilizer.set(plant.fertilizer); };
    const grown = plant.afterToday;
    if (!grown) { showFertilizer(); return; }

    const finish = () => {
      this.plant.set(grown);
      this.grown.set(true);
      showFertilizer();
    };
    void this.sounds.play('water', signal);
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      finish();
      return;
    }
    this.plant.set(plant);
    this.watering.set(true);
    this.growthTimer = window.setTimeout(finish, GROWTH_MS);
  }
}
