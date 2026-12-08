import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  input,
  output,
  signal,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { LocalizationPipe } from '@abp/ng.core';
import { ModalCloseDirective, ModalComponent } from '@abp/ng.theme.shared';
import { NgbModalOptions } from '@ng-bootstrap/ng-bootstrap';
import { ExternalProductDto } from '../../proxy/external-product-catalog';
import { DietaryVerificationStatus } from '../../proxy/preferences';
import { ItemCategory, SaveExternalProductDto } from '../../proxy/products';
import { DietaryAlertComponent } from '../../shared/components/dietary-alert/dietary-alert.component';
import { MedicalDisclaimerComponent } from '../../shared/components/medical-disclaimer/medical-disclaimer.component';
import {
  MAX_PRODUCT_NAME_LENGTH,
  SELECTABLE_ITEM_CATEGORIES,
  getNormalizedNutriScore,
  getNovaGroupBadgeClass,
  getNutriScoreBadgeClass,
  getValidNovaGroup,
  hasNonEmptyText,
  normalizeOptionalText,
  trimmedMaxLengthValidator,
  trimmedRequiredValidator,
} from '../catalog.helpers';

export interface SaveCatalogProductForm {
  category: FormControl<ItemCategory | null>;
  name: FormControl<string>;
}

@Component({
  selector: 'app-product-detail-modal',
  templateUrl: './product-detail-modal.component.html',
  styleUrl: './product-detail-modal.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    LocalizationPipe,
    ModalComponent,
    ModalCloseDirective,
    DietaryAlertComponent,
    MedicalDisclaimerComponent,
  ],
})
export class ProductDetailModalComponent {
  readonly DietaryVerificationStatus = DietaryVerificationStatus;
  readonly product = input<ExternalProductDto | null>(null);
  readonly visible = input<boolean>(false);
  readonly isSaving = input<boolean>(false);
  readonly saveSuccessMessage = input<string | null>(null);
  readonly saveError = input<string | null>(null);

  readonly visibleChange = output<boolean>();
  readonly saveProduct = output<SaveExternalProductDto>();
  readonly addToPantry = output<string>();

  readonly modalOptions: NgbModalOptions = { size: 'lg', scrollable: true };
  readonly categoryOptions = SELECTABLE_ITEM_CATEGORIES;

  readonly imageLoadFailed = signal(false);
  private lastImageUrl: string | null | undefined = undefined;
  private wasVisible = false;

  readonly showImage = computed(
    () => hasNonEmptyText(this.product()?.imageUrl) && !this.imageLoadFailed(),
  );
  readonly isAlreadySaved = computed(() => hasNonEmptyText(this.product()?.internalProductId));
  readonly requiresManualName = computed(() => !hasNonEmptyText(this.product()?.name));
  readonly canSaveProduct = computed(
    () => hasNonEmptyText(this.product()?.barcode) && !this.isAlreadySaved(),
  );

  readonly normalizedNutriScore = computed(() =>
    getNormalizedNutriScore(this.product()?.nutriScore),
  );
  readonly validNovaGroup = computed(() => getValidNovaGroup(this.product()?.novaGroup));
  readonly dietaryStatus = computed(
    () =>
      this.product()?.dietaryEvaluation?.verificationStatus ??
      DietaryVerificationStatus.NotConfigured,
  );

  readonly saveForm = new FormGroup<SaveCatalogProductForm>({
    category: new FormControl<ItemCategory | null>(null, {
      validators: [Validators.required],
    }),
    name: new FormControl<string>('', {
      nonNullable: true,
    }),
  });

  constructor() {
    effect(() => {
      const currentProduct = this.product();
      const isOpen = this.visible();

      if (!isOpen) {
        this.wasVisible = false;
        if (!currentProduct) {
          this.lastImageUrl = undefined;
          return;
        }
      }

      const currentImageUrl = currentProduct?.imageUrl ?? null;
      if (currentImageUrl !== this.lastImageUrl || (isOpen && !this.wasVisible)) {
        this.imageLoadFailed.set(false);
        this.lastImageUrl = currentImageUrl;
      }
      if (isOpen) {
        this.wasVisible = true;
      }

      const nameControl = this.saveForm.controls.name;
      if (!hasNonEmptyText(currentProduct?.name)) {
        nameControl.setValidators([
          trimmedRequiredValidator,
          trimmedMaxLengthValidator(MAX_PRODUCT_NAME_LENGTH),
        ]);
      } else {
        nameControl.clearValidators();
      }

      this.saveForm.reset({ category: null, name: '' }, { emitEvent: false });
      nameControl.updateValueAndValidity({ emitEvent: false });
      this.saveForm.controls.category.updateValueAndValidity({ emitEvent: false });
      this.saveForm.markAsPristine();
      this.saveForm.markAsUntouched();
    });
  }

  hasText(value: string | null | undefined): boolean {
    return hasNonEmptyText(value);
  }

  nutriScoreBadgeClass(score: string | null | undefined): string {
    return getNutriScoreBadgeClass(score);
  }

  novaGroupBadgeClass(nova: number | null | undefined): string {
    return getNovaGroupBadgeClass(nova);
  }

  onModalVisibleChange(nextVisible: boolean): void {
    if (!nextVisible && this.isSaving()) {
      return;
    }
    this.visibleChange.emit(nextVisible);
  }

  onImageError(): void {
    this.imageLoadFailed.set(true);
  }

  onAddToPantry(): void {
    const productId = normalizeOptionalText(this.product()?.internalProductId);
    if (!productId || this.isSaving()) {
      return;
    }
    this.addToPantry.emit(productId);
  }

  submitSave(): void {
    const currentProduct = this.product();
    if (!currentProduct || !this.canSaveProduct() || this.isSaving()) {
      return;
    }

    if (this.saveForm.invalid) {
      this.saveForm.markAllAsTouched();
      return;
    }

    const raw = this.saveForm.getRawValue();
    const barcode = normalizeOptionalText(currentProduct.barcode);
    const resolvedName = this.requiresManualName()
      ? normalizeOptionalText(raw.name)
      : normalizeOptionalText(currentProduct.name);

    if (!barcode || !resolvedName || raw.category === null) {
      this.saveForm.markAllAsTouched();
      return;
    }

    const dto: SaveExternalProductDto = {
      barcode,
      name: resolvedName,
      category: raw.category,
      brand: normalizeOptionalText(currentProduct.brand),
      quantity: normalizeOptionalText(currentProduct.quantity),
      ingredients: normalizeOptionalText(currentProduct.ingredients),
      allergens: normalizeOptionalText(currentProduct.allergens),
      externalCategories: normalizeOptionalText(currentProduct.category),
      imageUrl: normalizeOptionalText(currentProduct.imageUrl),
      nutriScore: getNormalizedNutriScore(currentProduct.nutriScore),
      novaGroup: getValidNovaGroup(currentProduct.novaGroup),
    };

    this.saveProduct.emit(dto);
  }
}
