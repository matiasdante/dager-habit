import { ChangeDetectionStrategy, Component, Directive, ElementRef, computed, inject, input, signal } from '@angular/core';
import { ApiError, messageOf } from './api';

export class FormFeedback {
  readonly fields = signal<Record<string, string>>({});
  readonly notice = signal<{ text: string; error: boolean } | null>(null);

  clear() { this.fields.set({}); this.notice.set(null); }

  clearField(name: string) {
    if (!this.fields()[name]) return;
    this.fields.update(fields => Object.fromEntries(Object.entries(fields).filter(([key]) => key !== name)));
  }

  report(error: unknown, source?: HTMLFormElement | HTMLInputElement) {
    const controls = source instanceof HTMLInputElement ? [source] : Array.from(source?.elements ?? []);
    const inputs = controls.filter((control): control is HTMLInputElement => control instanceof HTMLInputElement && control.name !== '');
    const errors = error instanceof ApiError ? error.fields : {};
    const invalid = inputs.filter(control => typeof errors[control.name]?.[0] === 'string');
    if (invalid.length) {
      this.fields.set(Object.fromEntries(invalid.map(control => [control.name, errors[control.name][0]])));
      this.focus(invalid[0]);
    } else {
      this.notice.set({ text: messageOf(error), error: true });
    }
  }

  rejectField(control: HTMLInputElement, text: string) {
    this.fields.set({ [control.name]: text });
    this.focus(control);
  }

  success(text: string) { this.notice.set({ text, error: false }); }

  private focus(control: HTMLInputElement) {
    requestAnimationFrame(() => { if (control.isConnected) control.focus(); });
  }
}

@Directive({
  selector: 'input[fieldFeedback]',
  host: {
    '[attr.aria-invalid]': 'message() ? "true" : null',
    '[attr.aria-describedby]': 'description()',
    '(input)': 'fieldFeedback().clearField(control.name)',
  },
})
export class FieldFeedback {
  readonly fieldFeedback = input.required<FormFeedback>();
  readonly fieldHelp = input('');
  protected readonly control = inject(ElementRef<HTMLInputElement>).nativeElement;
  protected readonly message = computed(() => this.fieldFeedback().fields()[this.control.name]);
  protected readonly description = computed(() =>
    [this.fieldHelp(), this.message() ? `${this.control.id}-error` : ''].filter(Boolean).join(' ') || null);
}

@Component({
  selector: 'app-form-notice',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (feedback().notice(); as notice) {
      <p [class]="notice.error ? 'error' : 'note'" [attr.role]="notice.error ? 'alert' : 'status'">{{ notice.text }}</p>
    }
  `,
})
export class FormNotice {
  readonly feedback = input.required<FormFeedback>();
}
