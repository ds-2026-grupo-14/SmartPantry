import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { LocalizationPipe } from '@abp/ng.core';

@Component({
  selector: 'app-medical-disclaimer',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [LocalizationPipe],
  template: `
    <aside
      class="alert alert-light border d-flex align-items-start gap-2 mb-0 medical-disclaimer"
      [class.py-2]="compact()"
      [class.px-3]="compact()"
      role="note"
    >
      <i class="fa-solid fa-circle-info text-primary mt-1 flex-shrink-0" aria-hidden="true"></i>
      <p class="mb-0 small text-body-secondary">
        {{ '::Catalog:MedicalDisclaimer' | abpLocalization }}
      </p>
    </aside>
  `,
})
export class MedicalDisclaimerComponent {
  readonly compact = input<boolean>(false);
}
