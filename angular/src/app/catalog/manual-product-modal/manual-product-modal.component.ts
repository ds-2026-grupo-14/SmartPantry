import { ChangeDetectionStrategy, Component, effect, input, output } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { LocalizationPipe } from '@abp/ng.core';
import { ModalCloseDirective, ModalComponent } from '@abp/ng.theme.shared';
import { NgbModalOptions } from '@ng-bootstrap/ng-bootstrap';
import { CreateManualProductDto, ItemCategory } from '../../proxy/products';
import {
  BARCODE_PATTERN,
  MAX_PRODUCT_ALLERGENS_LENGTH,
  MAX_PRODUCT_BRAND_LENGTH,
  MAX_PRODUCT_INGREDIENTS_LENGTH,
  MAX_PRODUCT_NAME_LENGTH,
  MAX_PRODUCT_QUANTITY_LENGTH,
  SELECTABLE_ITEM_CATEGORIES,
  normalizeOptionalText,
  trimmedBarcodeValidator,
  trimmedMaxLengthValidator,
  trimmedRequiredValidator,
} from '../catalog.helpers';

export interface ManualProductForm {
  name: FormControl<string>;
  category: FormControl<ItemCategory | null>;
  barcode: FormControl<string>;
  brand: FormControl<string>;
  quantity: FormControl<string>;
  ingredients: FormControl<string>;
  allergens: FormControl<string>;
}

@Component({
  selector: 'app-manual-product-modal',
  templateUrl: './manual-product-modal.component.html',
  styleUrl: './manual-product-modal.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, LocalizationPipe, ModalComponent, ModalCloseDirective],
})
export class ManualProductModalComponent {
  readonly visible = input<boolean>(false);
  readonly initialBarcode = input<string | null>(null);
  readonly isSaving = input<boolean>(false);
  readonly saveError = input<string | null>(null);

  readonly visibleChange = output<boolean>();
  readonly submitProduct = output<CreateManualProductDto>();

  readonly modalOptions: NgbModalOptions = { size: 'lg', scrollable: true };
  readonly categoryOptions = SELECTABLE_ITEM_CATEGORIES;

  readonly manualForm = new FormGroup<ManualProductForm>({
    name: new FormControl<string>('', {
      nonNullable: true,
      validators: [trimmedRequiredValidator, trimmedMaxLengthValidator(MAX_PRODUCT_NAME_LENGTH)],
    }),
    category: new FormControl<ItemCategory | null>(null, {
      validators: [Validators.required],
    }),
    barcode: new FormControl<string>('', {
      nonNullable: true,
      validators: [trimmedBarcodeValidator],
    }),
    brand: new FormControl<string>('', {
      nonNullable: true,
      validators: [trimmedMaxLengthValidator(MAX_PRODUCT_BRAND_LENGTH)],
    }),
    quantity: new FormControl<string>('', {
      nonNullable: true,
      validators: [trimmedMaxLengthValidator(MAX_PRODUCT_QUANTITY_LENGTH)],
    }),
    ingredients: new FormControl<string>('', {
      nonNullable: true,
      validators: [trimmedMaxLengthValidator(MAX_PRODUCT_INGREDIENTS_LENGTH)],
    }),
    allergens: new FormControl<string>('', {
      nonNullable: true,
      validators: [trimmedMaxLengthValidator(MAX_PRODUCT_ALLERGENS_LENGTH)],
    }),
  });

  private wasVisible = false;

  constructor() {
    effect(() => {
      const isOpen = this.visible();
      const rawInitialBarcode = normalizeOptionalText(this.initialBarcode());

      if (isOpen && !this.wasVisible) {
        const prefilledBarcode =
          rawInitialBarcode && BARCODE_PATTERN.test(rawInitialBarcode) ? rawInitialBarcode : '';

        this.manualForm.reset(
          {
            name: '',
            category: null,
            barcode: prefilledBarcode,
            brand: '',
            quantity: '',
            ingredients: '',
            allergens: '',
          },
          { emitEvent: false },
        );
        this.manualForm.markAsPristine();
        this.manualForm.markAsUntouched();
      }

      this.wasVisible = isOpen;
    });
  }

  onModalVisibleChange(nextVisible: boolean): void {
    if (!nextVisible && this.isSaving()) {
      return;
    }
    this.visibleChange.emit(nextVisible);
  }

  submit(): void {
    if (this.isSaving()) {
      return;
    }

    if (this.manualForm.invalid) {
      this.manualForm.markAllAsTouched();
      return;
    }

    const raw = this.manualForm.getRawValue();
    const resolvedName = normalizeOptionalText(raw.name);
    if (!resolvedName || raw.category === null) {
      this.manualForm.markAllAsTouched();
      return;
    }

    const dto: CreateManualProductDto = {
      barcode: normalizeOptionalText(raw.barcode),
      name: resolvedName,
      category: raw.category,
      brand: normalizeOptionalText(raw.brand),
      quantity: normalizeOptionalText(raw.quantity),
      ingredients: normalizeOptionalText(raw.ingredients),
      allergens: normalizeOptionalText(raw.allergens),
    };

    this.submitProduct.emit(dto);
  }
}
