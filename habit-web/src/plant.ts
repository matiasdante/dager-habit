import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { PlantInfo } from './api';

interface Stroke { d: string; dash?: string; fill?: string }

const INK = ['#2A2118', '#3F3220', '#54421F', '#6A5230', '#8A6A3B'];
const STAGES = ['seed', 'sprout', 'young', 'adult', 'flowering'];
const HEIGHT = [16, 72, 112, 146, 152];
const LEAVES = [0, 2, 4, 6, 6];
const NAMES: Record<string, string> = {
  none: 'Todavía no hay planta', seed: 'Semilla', sprout: 'Brote', young: 'Planta joven', adult: 'Planta adulta',
  flowering: 'Planta en flor', dead: 'Planta descansando',
};

const point = (x: number, y: number) => `${x.toFixed(1)},${y.toFixed(1)}`;

/** Una hoja: dos curvas desde la base hasta la punta, girada `angle` grados. */
function leaf(x: number, y: number, angle: number, length: number): string {
  const rad = angle * Math.PI / 180;
  const at = (u: number, v: number) => point(x + u * Math.cos(rad) - v * Math.sin(rad), y + u * Math.sin(rad) + v * Math.cos(rad));
  const half = length * 0.34;
  return `M${at(0, 0)} Q${at(length * 0.45, -half)} ${at(length, 0)} Q${at(length * 0.45, half)} ${at(0, 0)}`;
}

@Component({
  selector: 'app-plant',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <figure class="plant" [class.dead]="plant().stage === 'dead'">
      <svg viewBox="10 46 180 188" role="img" [attr.aria-label]="label()" focusable="false">
        <path d="M30 222 H170" stroke="#2A2118" stroke-width="2.5" stroke-linecap="round" fill="none" />
        @for (stroke of strokes(); track $index) {
          <path [attr.d]="stroke.d" [attr.stroke]="color()" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round"
            [attr.stroke-dasharray]="stroke.dash ?? null" [attr.fill]="stroke.fill ?? 'none'" />
        }
        @if (flower(); as top) {
          <g [attr.transform]="'translate(' + top.x + ' ' + top.y + ')'" fill="#5B2D8E">
            @for (angle of [0, 72, 144, 216, 288]; track angle) {
              <circle r="8" cx="0" cy="-10" [attr.transform]="'rotate(' + angle + ')'" />
            }
            <circle r="4" fill="#E3C48C" />
          </g>
        }
        @if (life() > 1) {
          <g transform="translate(160 82) rotate(-8)">
            <circle r="26" fill="none" stroke="#5B2D8E" stroke-width="2" />
            <circle r="21" fill="none" stroke="#5B2D8E" stroke-width="1" />
            <text y="1" text-anchor="middle" font-family="Courier Prime, monospace" font-weight="700" font-size="9" fill="#5B2D8E">VIDA</text>
            <text y="13" text-anchor="middle" font-family="Courier Prime, monospace" font-weight="700" font-size="11" fill="#5B2D8E">{{ life() }}</text>
          </g>
        }
      </svg>
      <figcaption>{{ caption() }}</figcaption>
    </figure>
  `,
})
export class PlantView {
  readonly plant = input.required<PlantInfo>();

  readonly life = computed(() => this.plant().lives.length);
  readonly stageIndex = computed(() => Math.max(0, STAGES.indexOf(this.plant().stage)));
  readonly color = computed(() => this.plant().stage === 'dead' ? INK[4] : INK[Math.min(4, this.plant().wilt)]);

  readonly label = computed(() => {
    const { stage, wilt } = this.plant();
    if (stage === 'none') return NAMES.none;
    if (stage === 'dead') return `${NAMES.dead}: terminó su vida ${this.life()} y queda guardada`;
    return `${NAMES[stage]}, nivel ${wilt} de 4 de marchitado`;
  });

  readonly caption = computed(() => {
    const plant = this.plant();
    if (plant.stage === 'none') return 'Tu primer repaso o volcado planta la semilla.';
    if (plant.stage === 'dead') {
      const last = plant.lives[plant.lives.length - 1];
      return `Vida ${this.life()}, ${last.fulfilledDays} días. Tu próximo día cumplido planta una semilla nueva.`;
    }
    if (plant.wilt === 0) return NAMES[plant.stage];
    const missing = Math.max(1, 3 - plant.recoveryDays);
    return `${NAMES[plant.stage]}, marchitada nivel ${plant.wilt}. ${missing === 1 ? 'Falta 1 día cumplido' : `Faltan ${missing} días cumplidos`} seguidos para recuperarla.`;
  });

  private readonly geometry = computed(() => {
    const { stage, wilt } = this.plant();
    const index = this.stageIndex();
    const height = HEIGHT[index] * [1, 0.97, 0.9, 0.8, 0.58][wilt];
    const bend = wilt * 11 * (wilt >= 4 ? 1.4 : 1);
    const base = { x: 100, y: 222 };
    const top = { x: 100 + bend, y: 222 - height };
    const control = { x: 100 + bend * 0.15, y: 222 - height * 0.62 };
    const along = (t: number) => ({
      x: (1 - t) ** 2 * base.x + 2 * (1 - t) * t * control.x + t ** 2 * top.x,
      y: (1 - t) ** 2 * base.y + 2 * (1 - t) * t * control.y + t ** 2 * top.y,
    });
    return { stage, wilt, index, base, top, control, along };
  });

  readonly strokes = computed<Stroke[]>(() => {
    const plant = this.plant();
    if (plant.stage === 'none') return [];
    if (plant.stage === 'dead') return this.lying();
    const { wilt, index, base, top, control, along } = this.geometry();
    if (index === 0) {
      return [
        { d: `M${point(base.x, base.y - 1)} q-17 -5 -3 -21 q17 5 3 21 z`, fill: 'none' },
        { d: `M${point(base.x - 3, base.y - 22)} q3 -11 9 -14` },
      ];
    }
    const strokes: Stroke[] = [{ d: `M${point(base.x, base.y)} Q${point(control.x, control.y)} ${point(top.x, top.y)}` }];
    const count = wilt >= 4 ? 1 : LEAVES[index] - (wilt >= 3 ? 2 : 0);
    const droop = wilt * 15;
    const size = 24 + index * 4;
    for (let n = 0; n < count; n++) {
      const t = 0.3 + 0.62 * (count === 1 ? 0.5 : n / (count - 1));
      const spot = along(t);
      const right = n % 2 === 0;
      strokes.push({ d: leaf(spot.x, spot.y, right ? -38 + droop : 218 - droop, size * (wilt >= 4 ? 0.9 : 1)) });
    }
    if (index === 3 && wilt < 3) strokes.push({ d: leaf(top.x, top.y, -90 + wilt * 20, 16) });
    return strokes;
  });

  /** Solo la planta sana en flor lleva flor; con cualquier marchitado queda el capullo cerrado. */
  readonly flower = computed(() => {
    const { index, wilt, top } = this.geometry();
    return this.plant().stage === 'flowering' && wilt === 0 && index === 4 ? { x: top.x, y: top.y - 4 } : null;
  });

  /** Como flor prensada: acostada, punteada y en sepia. */
  private lying(): Stroke[] {
    const strokes: Stroke[] = [{ d: 'M30 210 Q96 194 172 205', dash: '2 7' }];
    [52, 88, 124, 156].forEach((x, n) => strokes.push({
      d: leaf(x, 202 - (n % 2) * 3, n % 2 === 0 ? -150 : 150, 30), dash: '2 5',
    }));
    return strokes;
  }
}
