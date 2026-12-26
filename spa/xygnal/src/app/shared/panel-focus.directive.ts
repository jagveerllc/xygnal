import { afterNextRender, Directive, DOCUMENT, ElementRef, inject, OnDestroy } from '@angular/core';

/**
 * A form or a record that takes the place of a list: `<section appPanelFocus>`. Focus moves into it when it opens, and
 * back to what opened it when it closes.
 */
@Directive({
  selector: '[appPanelFocus]',
  host: { tabindex: '-1', class: 'focus:outline-none' },
})
export class PanelFocusDirective implements OnDestroy {
  private readonly document = inject(DOCUMENT);
  private readonly opener = this.document.activeElement;

  constructor() {
    const panel = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    afterNextRender(() => panel.focus());
  }

  ngOnDestroy() {
    // Once the list is back on the page, and only if the person hasn't moved on.
    setTimeout(() => {
      if (this.document.activeElement !== this.document.body) return;
      if (this.opener instanceof HTMLElement && this.opener.isConnected) this.opener.focus();
    });
  }
}
