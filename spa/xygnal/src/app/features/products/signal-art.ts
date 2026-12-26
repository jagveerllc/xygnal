import { Component } from '@angular/core';

/** A decorative field of overlapping waves. This is never used to represent activity. */
@Component({
  selector: 'app-signal-art',
  host: { class: 'block pointer-events-none', 'aria-hidden': 'true' },
  template: ` <svg class="block size-full" viewBox="0 0 510 240" fill="none">
    <defs>
      <linearGradient id="signal" x1="0" y1="0" x2="1" y2="0">
        <stop stop-color="#d9b1ff" stop-opacity="0" />
        <stop offset=".25" stop-color="#d9b1ff" stop-opacity=".8" />
        <stop offset=".56" stop-color="#ffe1ac" />
        <stop offset=".78" stop-color="#ff8254" />
        <stop offset="1" stop-color="#ff9565" stop-opacity="0" />
      </linearGradient>
      <radialGradient id="glow">
        <stop stop-color="#fa7539" stop-opacity=".26" />
        <stop offset="1" stop-color="#fa7539" stop-opacity="0" />
      </radialGradient>
    </defs>
    <ellipse cx="315" cy="105" rx="164" ry="115" fill="url(#glow)" />
    @for (x of [88, 171, 255, 339, 422]; track x) {
      <path
        [attr.d]="'M' + x + ' 22v198'"
        stroke="#ffb082"
        stroke-opacity=".28"
        stroke-dasharray="2 5"
      />
    }
    @for (row of rows; track $index) {
      <path
        [attr.d]="row"
        stroke="url(#signal)"
        stroke-width="1"
        [attr.opacity]="0.95 - $index * 0.02"
      ></path>
    }
    <circle cx="339" cy="35" r="4" fill="#ffdeb3" />
    <circle cx="339" cy="35" r="11" stroke="#ffb082" stroke-opacity=".55" />
    <circle cx="171" cy="98" r="3.5" fill="#e0beff" />
    <circle cx="171" cy="98" r="10" stroke="#d9b1ff" stroke-opacity=".55" />
  </svg>`,
})
export class SignalArt {
  readonly rows = Array.from({ length: 32 }, (_, i) => {
    const points = [];
    for (let x = 0; x <= 510; x += 2) {
      const peak = (center: number, width: number) => Math.exp(-(((x - center) / width) ** 2));
      const y =
        168 +
        i * 1.68 -
        (70 - i * 1.85) * peak(171 + i * 2.3, 53) -
        (133 - i * 3.7) * peak(339 - i * 3, 49 + i * 0.55) -
        34 * peak(445 - i * 1.36, 42);
      points.push(x + ',' + y.toFixed(1));
    }
    return 'M' + points.join(' ');
  });
}
