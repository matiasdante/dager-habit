import { ChangeDetectionStrategy, Component, Directive, ElementRef, computed, inject, input, signal } from '@angular/core';
import { ApiError, messageOf } from './api';

type FormControl = HTMLInputElement | HTMLSelectElement;
const isFormControl = (control: Element): control is FormControl => control instanceof HTMLInputElement || control instanceof HTMLSelectElement;

export class FormFeedback {
  readonly fields = signal<Record<string, string>>({});
  readonly notice = signal<{ text: string; error: boolean } | null>(null);

  clear() { this.fields.set({}); this.notice.set(null); }

  clearField(name: string) {
    if (!this.fields()[name]) return;
    this.fields.update(fields => Object.fromEntries(Object.entries(fields).filter(([key]) => key !== name)));
  }

  report(error: unknown, source?: HTMLFormElement | FormControl) {
    const controls = source instanceof HTMLFormElement ? Array.from(source.elements) : source ? [source] : [];
    const inputs = controls.filter(isFormControl).filter(control => control.name !== '');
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

  private focus(control: FormControl) {
    requestAnimationFrame(() => { if (control.isConnected) control.focus(); });
  }
}

@Directive({
  selector: 'input[fieldFeedback], select[fieldFeedback]',
  host: {
    '[attr.aria-invalid]': 'message() ? "true" : null',
    '[attr.aria-describedby]': 'description()',
    '(input)': 'fieldFeedback().clearField(control.name)',
  },
})
export class FieldFeedback {
  readonly fieldFeedback = input.required<FormFeedback>();
  readonly fieldHelp = input('');
  protected readonly control = inject(ElementRef<FormControl>).nativeElement;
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
