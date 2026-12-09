import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';
import { DietaryVerificationStatus } from '../proxy/preferences';
import { ItemCategory } from '../proxy/products';

export const CATALOG_PAGE_SIZE = 10;
export const BARCODE_PATTERN = /^[0-9]{1,32}$/;
export const MIN_SEARCH_QUERY_LENGTH = 2;
export const MAX_SEARCH_QUERY_LENGTH = 100;
export const MAX_PRODUCT_NAME_LENGTH = 128;
export const MAX_PRODUCT_BRAND_LENGTH = 64;
export const MAX_PRODUCT_QUANTITY_LENGTH = 32;
export const MAX_PRODUCT_INGREDIENTS_LENGTH = 1024;
export const MAX_PRODUCT_ALLERGENS_LENGTH = 256;
export const DUPLICATE_PRODUCT_BARCODE_ERROR_CODE = 'SmartPantry:Product:DuplicateBarcode';

export interface SelectableItemCategoryOption {
  value: ItemCategory;
  labelKey: string;
}

export const SELECTABLE_ITEM_CATEGORIES: readonly SelectableItemCategoryOption[] = [
  ItemCategory.Dairy,
  ItemCategory.Bakery,
  ItemCategory.Beverages,
  ItemCategory.CannedGoods,
  ItemCategory.DryGoods,
  ItemCategory.FruitsAndVegetables,
  ItemCategory.MeatAndFish,
  ItemCategory.Snacks,
  ItemCategory.Condiments,
  ItemCategory.Frozen,
  ItemCategory.Cleaning,
  ItemCategory.Pasta,
  ItemCategory.Other,
].map(value => ({
  value,
  labelKey: `::Enum:ItemCategory.${value}`,
}));

export const trimmedRequiredValidator: ValidatorFn = (
  control: AbstractControl,
): ValidationErrors | null => {
  const value = String(control.value ?? '').trim();
  return value.length === 0 ? { required: true } : null;
};

export const trimmedBarcodeValidator: ValidatorFn = (
  control: AbstractControl,
): ValidationErrors | null => {
  const value = String(control.value ?? '').trim();
  if (value.length === 0) {
    return null;
  }
  return BARCODE_PATTERN.test(value) ? null : { barcodeFormat: true };
};

export function trimmedMinLengthValidator(min: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const value = String(control.value ?? '').trim();
    if (value.length === 0) {
      return null;
    }
    return value.length < min
      ? { minlength: { requiredLength: min, actualLength: value.length } }
      : null;
  };
}

export function trimmedMaxLengthValidator(max: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const value = String(control.value ?? '').trim();
    if (value.length === 0) {
      return null;
    }
    return value.length > max
      ? { maxlength: { requiredLength: max, actualLength: value.length } }
      : null;
  };
}

export function hasNonEmptyText(value: string | null | undefined): boolean {
  return typeof value === 'string' && value.trim().length > 0;
}

export function normalizeOptionalText(value: string | null | undefined): string | null {
  if (typeof value !== 'string') {
    return null;
  }
  const trimmed = value.trim();
  return trimmed.length > 0 ? trimmed : null;
}

export function getNormalizedNutriScore(score: string | null | undefined): string | null {
  const normalized = normalizeOptionalText(score)?.toUpperCase();
  if (!normalized || !/^[A-E]$/.test(normalized)) {
    return null;
  }
  return normalized;
}

export function getNutriScoreBadgeClass(score: string | null | undefined): string {
  const normalized = getNormalizedNutriScore(score);
  if (!normalized) {
    return 'nutriscore-badge';
  }
  return `nutriscore-badge nutriscore-${normalized.toLowerCase()}`;
}

export function getValidNovaGroup(nova: number | null | undefined): number | null {
  if (typeof nova !== 'number' || !Number.isInteger(nova) || nova < 1 || nova > 4) {
    return null;
  }
  return nova;
}

export function getNovaGroupBadgeClass(nova: number | null | undefined): string {
  const validNova = getValidNovaGroup(nova);
  if (!validNova) {
    return 'nova-badge';
  }
  return `nova-badge nova-${validNova}`;
}

export function getDietaryStatusLocalizationKey(status?: DietaryVerificationStatus): string {
  switch (status) {
    case DietaryVerificationStatus.Compatible:
      return '::Catalog:DietaryStatus:Compatible';
    case DietaryVerificationStatus.Warning:
      return '::Catalog:DietaryStatus:Warning';
    case DietaryVerificationStatus.Unverifiable:
      return '::Catalog:DietaryStatus:Unverifiable';
    default:
      return '::Catalog:DietaryStatus:NotConfigured';
  }
}

export function getDietaryAlertClass(status?: DietaryVerificationStatus): string {
  switch (status) {
    case DietaryVerificationStatus.Warning:
      return 'alert-warning';
    case DietaryVerificationStatus.Unverifiable:
      return 'alert-secondary';
    case DietaryVerificationStatus.Compatible:
      return 'alert-success';
    default:
      return 'alert-light border text-muted';
  }
}

export function getDietaryBadgeClass(status?: DietaryVerificationStatus): string {
  switch (status) {
    case DietaryVerificationStatus.Warning:
      return 'text-bg-warning';
    case DietaryVerificationStatus.Unverifiable:
      return 'text-bg-secondary';
    case DietaryVerificationStatus.Compatible:
      return 'text-bg-success';
    default:
      return 'text-bg-light';
  }
}

export function extractAbpErrorCode(error: unknown): string | null {
  if (typeof error !== 'object' || error === null) {
    return null;
  }

  const root = error as Record<string, unknown>;
  const outerError =
    typeof root['error'] === 'object' && root['error'] !== null
      ? (root['error'] as Record<string, unknown>)
      : null;

  if (!outerError) {
    return typeof root['code'] === 'string' ? root['code'] : null;
  }

  const innerError =
    typeof outerError['error'] === 'object' && outerError['error'] !== null
      ? (outerError['error'] as Record<string, unknown>)
      : null;

  if (innerError && typeof innerError['code'] === 'string') {
    return innerError['code'];
  }

  return typeof outerError['code'] === 'string' ? outerError['code'] : null;
}
