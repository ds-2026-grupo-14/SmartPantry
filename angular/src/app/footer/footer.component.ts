import { LocalizationPipe } from '@abp/ng.core';
import { ChangeDetectionStrategy, Component } from '@angular/core';

@Component({
  selector: 'abp-footer',
  imports: [LocalizationPipe],
  template: `
    <div class="lpx-footbar-container end-0">
      <div class="lpx-footbar">
        <div class="lpx-footbar-copyright">
          <span>{{ currentYear }}© </span>
          <a href="https://leptontheme.com/" target="_blank" rel="noopener noreferrer">Lepton Theme</a>
          <span> by </span>
          <a href="https://volosoft.com/" target="_blank" rel="noopener noreferrer">Volosoft</a>
        </div>
        <div class="lpx-footbar-solo-links">
          <a href="#" (click)="onPlaceholderLinkClick($event)">{{ '::Footer:About' | abpLocalization }}</a>
          <a href="#" (click)="onPlaceholderLinkClick($event)">{{ '::Footer:Privacy' | abpLocalization }}</a>
          <a href="#" (click)="onPlaceholderLinkClick($event)">{{ '::Footer:Contact' | abpLocalization }}</a>
        </div>
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
})
export class FooterComponent {
  currentYear = new Date().getFullYear();

  onPlaceholderLinkClick(event: Event): void {
    event.preventDefault();
  }
}
