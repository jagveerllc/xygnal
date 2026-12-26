import { Component, Directive, ElementRef, inject, input } from '@angular/core';
import {
  AbstractControl,
  NG_VALIDATORS,
  NgModel,
  ValidationErrors,
  Validator,
} from '@angular/forms';

const scheme = /^[a-z][a-z\d+.-]*:/i;
const complete = (text: string) => (!text || scheme.test(text) ? text : 'https://' + text);

function isWebAddress(text: string) {
  if (/\s/.test(text) || !URL.canParse(text)) return false;
  const { protocol, hostname } = new URL(text);
  return /^https?:$/.test(protocol) && /[^.]\.[^.]/.test(hostname);
}

/** A text field for a web address. People can leave out `https://`: it is added when they leave the field. */
@Directive({
  selector: 'input[appWebAddress]',
  providers: [{ provide: NG_VALIDATORS, useExisting: WebAddressDirective, multi: true }],
  host: { inputmode: 'url', autocapitalize: 'none', spellcheck: 'false', '(change)': 'complete()' },
})
export class WebAddressDirective implements Validator {
  private readonly input = inject<ElementRef<HTMLInputElement>>(ElementRef).nativeElement;

  complete() {
    const address = complete(this.input.value.trim());
    if (address === this.input.value) return;
    this.input.value = address;
    this.input.dispatchEvent(new Event('input'));
  }

  validate({ value }: AbstractControl<string | null>): ValidationErrors | null {
    const text = complete(value?.trim() ?? '');
    const webAddress =
      text && !isWebAddress(text) ? 'Enter a web address, such as example.org.' : '';
    // The browser shows it in forms that leave the checks to it.
    this.input.setCustomValidity(webAddress);
    return webAddress ? { webAddress } : null;
  }
}

/** What is wrong with the address, once the person has left the field. */
@Component({
  selector: 'app-web-address-error',
  template: `
    @if (of().touched && of().errors?.['webAddress']; as message) {
      <span class="field-error block" role="alert">{{ message }}</span>
    }
  `,
})
export class WebAddressError {
  readonly of = input.required<NgModel>();
}
