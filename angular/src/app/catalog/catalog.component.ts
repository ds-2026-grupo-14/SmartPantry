import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgbPaginationModule } from '@ng-bootstrap/ng-bootstrap';
import { EMPTY, Subject, catchError, of, switchMap, tap } from 'rxjs';
import { LocalizationPipe } from '@abp/ng.core';
import {
  ExternalProductCatalogService,
  ExternalProductDto,
  ExternalProductQueryStatus,
} from '../proxy/external-product-catalog';
import { DietaryVerificationStatus } from '../proxy/preferences';
import {
  CreateManualProductDto,
  ProductDto,
  ProductService,
  SaveExternalProductDto,
} from '../proxy/products';
import { MedicalDisclaimerComponent } from '../shared/components/medical-disclaimer/medical-disclaimer.component';
import { ManualProductModalComponent } from './manual-product-modal/manual-product-modal.component';
import { ProductDetailModalComponent } from './product-detail-modal/product-detail-modal.component';
import {
  CATALOG_PAGE_SIZE,
  DUPLICATE_PRODUCT_BARCODE_ERROR_CODE,
  MAX_SEARCH_QUERY_LENGTH,
  MIN_SEARCH_QUERY_LENGTH,
  extractAbpErrorCode,
  getDietaryBadgeClass,
  getDietaryStatusLocalizationKey,
  getNormalizedNutriScore,
  getNovaGroupBadgeClass,
  getNutriScoreBadgeClass,
  getValidNovaGroup,
  hasNonEmptyText,
  normalizeOptionalText,
  trimmedBarcodeValidator,
  trimmedMaxLengthValidator,
  trimmedMinLengthValidator,
  trimmedRequiredValidator,
} from './catalog.helpers';

export type CatalogSearchMode = 'barcode' | 'text';
export type CatalogViewStatus = 'idle' | 'loading' | 'error' | 'empty' | 'results';

type CatalogSearchRequest =
  | { mode: 'barcode'; barcode: string }
  | { mode: 'text'; query: string; page: number };

@Component({
  selector: 'app-catalog',
  templateUrl: './catalog.component.html',
  styleUrl: './catalog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    NgbPaginationModule,
    LocalizationPipe,
    MedicalDisclaimerComponent,
    ProductDetailModalComponent,
    ManualProductModalComponent,
  ],
})
export class CatalogComponent {
  private readonly externalCatalogService = inject(ExternalProductCatalogService);
  private readonly productService = inject(ProductService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  readonly pageSize = CATALOG_PAGE_SIZE;

  readonly searchMode = signal<CatalogSearchMode>('barcode');
  readonly viewStatus = signal<CatalogViewStatus>('idle');
  readonly queryStatus = signal<ExternalProductQueryStatus | null>(null);
  readonly products = signal<ExternalProductDto[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);

  readonly selectedProduct = signal<ExternalProductDto | null>(null);
  readonly isDetailModalOpen = signal(false);
  readonly isSaving = signal(false);
  readonly saveSuccessMessage = signal<string | null>(null);
  readonly saveError = signal<string | null>(null);
  readonly failedCardImages = signal<ReadonlySet<string>>(new Set());

  readonly isManualModalOpen = signal(false);
  readonly manualInitialBarcode = signal<string | null>(null);
  readonly isSavingManual = signal(false);
  readonly manualSaveError = signal<string | null>(null);
  readonly lastCreatedManualProduct = signal<ProductDto | null>(null);

  readonly errorMessageKey = computed(() => {
    switch (this.queryStatus()) {
      case ExternalProductQueryStatus.RateLimitExceeded:
        return '::Catalog:RateLimitExceeded';
      case ExternalProductQueryStatus.ServiceUnavailable:
        return '::Catalog:ServiceUnavailable';
      default:
        return '::Catalog:NetworkError';
    }
  });

  readonly emptyMessageKey = computed(() =>
    this.searchMode() === 'text' ? '::Catalog:EmptyResults' : '::Catalog:NotFound',
  );

  readonly barcodeForm = new FormGroup({
    barcode: new FormControl<string>('', {
      nonNullable: true,
      validators: [trimmedRequiredValidator, trimmedBarcodeValidator],
    }),
  });

  readonly textForm = new FormGroup({
    query: new FormControl<string>('', {
      nonNullable: true,
      validators: [
        trimmedRequiredValidator,
        trimmedMinLengthValidator(MIN_SEARCH_QUERY_LENGTH),
        trimmedMaxLengthValidator(MAX_SEARCH_QUERY_LENGTH),
      ],
    }),
  });

  private readonly searchTrigger$ = new Subject<CatalogSearchRequest | null>();
  private lastRequest: CatalogSearchRequest | null = null;

  constructor() {
    this.searchTrigger$
      .pipe(
        switchMap(request => {
          if (request === null) {
            return EMPTY;
          }

          this.viewStatus.set('loading');
          this.queryStatus.set(null);
          this.failedCardImages.set(new Set());

          if (request.mode === 'barcode') {
            return this.externalCatalogService
              .getByBarcode({ barcode: request.barcode }, { skipHandleError: true })
              .pipe(
                tap(res => this.handleBarcodeResponse(res.status, res.product ?? null)),
                catchError((err: unknown) => {
                  this.handleHttpError(err);
                  return of(null);
                }),
              );
          }

          const skipCount = (request.page - 1) * this.pageSize;
          return this.externalCatalogService
            .search(
              {
                query: request.query,
                skipCount,
                maxResultCount: this.pageSize,
              },
              { skipHandleError: true },
            )
            .pipe(
              tap(res =>
                this.handleSearchResponse(
                  res.status,
                  res.results?.items ?? [],
                  res.results?.totalCount ?? 0,
                ),
              ),
              catchError((err: unknown) => {
                this.handleHttpError(err);
                return of(null);
              }),
            );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();
  }

  selectMode(mode: CatalogSearchMode): void {
    if (this.searchMode() === mode) {
      return;
    }

    this.searchMode.set(mode);
    this.lastRequest = null;
    this.searchTrigger$.next(null);
    this.products.set([]);
    this.totalCount.set(0);
    this.page.set(1);
    this.queryStatus.set(null);
    this.failedCardImages.set(new Set());
    this.viewStatus.set('idle');
  }

  searchByBarcode(): void {
    if (this.barcodeForm.invalid) {
      this.barcodeForm.markAllAsTouched();
      return;
    }

    const barcode = this.barcodeForm.controls.barcode.value.trim();
    this.page.set(1);
    this.lastRequest = { mode: 'barcode', barcode };
    this.searchTrigger$.next(this.lastRequest);
  }

  searchByText(): void {
    if (this.textForm.invalid) {
      this.textForm.markAllAsTouched();
      return;
    }

    const query = this.textForm.controls.query.value.trim();
    this.page.set(1);
    this.lastRequest = { mode: 'text', query, page: 1 };
    this.searchTrigger$.next(this.lastRequest);
  }

  onPageChange(nextPage: number): void {
    if (this.searchMode() !== 'text' || !this.lastRequest || this.lastRequest.mode !== 'text') {
      return;
    }

    this.page.set(nextPage);
    this.lastRequest = { ...this.lastRequest, page: nextPage };
    this.searchTrigger$.next(this.lastRequest);
  }

  retry(): void {
    if (!this.lastRequest) {
      return;
    }

    this.searchTrigger$.next({ ...this.lastRequest });
  }

  openDetail(product: ExternalProductDto): void {
    this.selectedProduct.set(product);
    this.saveSuccessMessage.set(null);
    this.saveError.set(null);
    this.isDetailModalOpen.set(true);
  }

  onDetailModalVisibleChange(visible: boolean): void {
    if (!visible && this.isSaving()) {
      return;
    }

    this.isDetailModalOpen.set(visible);
    if (!visible) {
      this.saveSuccessMessage.set(null);
      this.saveError.set(null);
    }
  }

  onSaveProduct(dto: SaveExternalProductDto): void {
    if (this.isSaving()) {
      return;
    }

    this.isSaving.set(true);
    this.saveSuccessMessage.set(null);
    this.saveError.set(null);

    this.productService
      .saveFromExternal(dto, { skipHandleError: true })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: saved => {
          const savedBarcode = dto.barcode.trim();
          const patchProduct = (item: ExternalProductDto): ExternalProductDto => {
            if (item.barcode?.trim() !== savedBarcode) {
              return item;
            }
            return {
              ...item,
              internalProductId: saved.id ?? item.internalProductId,
              name: hasNonEmptyText(item.name) ? item.name : (saved.name ?? dto.name),
            };
          };

          this.products.update(items => items.map(patchProduct));

          const currentSelected = this.selectedProduct();
          if (currentSelected && currentSelected.barcode?.trim() === savedBarcode) {
            this.selectedProduct.set(patchProduct(currentSelected));
          }

          this.saveSuccessMessage.set('::Catalog:SavedSuccess');
          this.isSaving.set(false);
        },
        error: () => {
          this.saveError.set('::Catalog:SaveError');
          this.isSaving.set(false);
        },
      });
  }

  openManualModal(prefillBarcode?: string | null): void {
    this.manualSaveError.set(null);
    this.manualInitialBarcode.set(normalizeOptionalText(prefillBarcode));
    this.isManualModalOpen.set(true);
  }

  openManualModalFromEmptyState(): void {
    const prefill =
      this.searchMode() === 'barcode' && this.lastRequest?.mode === 'barcode'
        ? this.lastRequest.barcode
        : null;
    this.openManualModal(prefill);
  }

  onManualModalVisibleChange(visible: boolean): void {
    if (!visible && this.isSavingManual()) {
      return;
    }

    this.isManualModalOpen.set(visible);
    if (!visible) {
      this.manualSaveError.set(null);
      this.manualInitialBarcode.set(null);
    }
  }

  dismissManualSuccess(): void {
    this.lastCreatedManualProduct.set(null);
  }

  onCreateManualProduct(dto: CreateManualProductDto): void {
    if (this.isSavingManual()) {
      return;
    }

    this.isSavingManual.set(true);
    this.manualSaveError.set(null);

    this.productService
      .createManual(dto, { skipHandleError: true })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: saved => {
          const savedBarcode = normalizeOptionalText(saved.barcode);
          if (savedBarcode && saved.id) {
            this.products.update(items =>
              items.map(item =>
                item.barcode?.trim() === savedBarcode
                  ? { ...item, internalProductId: saved.id }
                  : item,
              ),
            );
          }

          this.isSavingManual.set(false);
          this.isManualModalOpen.set(false);
          this.manualInitialBarcode.set(null);
          this.lastCreatedManualProduct.set(saved);
        },
        error: (err: unknown) => {
          const errorCode = extractAbpErrorCode(err);
          this.manualSaveError.set(
            errorCode === DUPLICATE_PRODUCT_BARCODE_ERROR_CODE
              ? '::Catalog:ManualModal:DuplicateBarcodeError'
              : '::Catalog:ManualModal:SaveError',
          );
          this.isSavingManual.set(false);
        },
      });
  }

  hasText(value: string | null | undefined): boolean {
    return hasNonEmptyText(value);
  }

  normalizedNutriScore(score: string | null | undefined): string | null {
    return getNormalizedNutriScore(score);
  }

  nutriScoreBadgeClass(score: string | null | undefined): string {
    return getNutriScoreBadgeClass(score);
  }

  validNovaGroup(nova: number | null | undefined): number | null {
    return getValidNovaGroup(nova);
  }

  novaGroupBadgeClass(nova: number | null | undefined): string {
    return getNovaGroupBadgeClass(nova);
  }

  shouldShowCardDietaryBadge(product: ExternalProductDto): boolean {
    const status = product.dietaryEvaluation?.verificationStatus;
    return (
      status === DietaryVerificationStatus.Warning ||
      status === DietaryVerificationStatus.Unverifiable ||
      status === DietaryVerificationStatus.Compatible
    );
  }

  dietaryBadgeClass(status?: DietaryVerificationStatus): string {
    return getDietaryBadgeClass(status);
  }

  dietaryStatusKey(status?: DietaryVerificationStatus): string {
    return getDietaryStatusLocalizationKey(status);
  }

  shouldShowCardImage(product: ExternalProductDto, index: number): boolean {
    return (
      hasNonEmptyText(product.imageUrl) &&
      !this.failedCardImages().has(this.cardImageKey(product, index))
    );
  }

  onCardImageError(product: ExternalProductDto, index: number): void {
    const key = this.cardImageKey(product, index);
    this.failedCardImages.update(current => {
      const next = new Set(current);
      next.add(key);
      return next;
    });
  }

  private cardImageKey(product: ExternalProductDto, index: number): string {
    return product.barcode?.trim() || `idx-${index}`;
  }

  private handleBarcodeResponse(
    status: ExternalProductQueryStatus | undefined,
    product: ExternalProductDto | null,
  ): void {
    if (status === ExternalProductQueryStatus.Found) {
      if (product) {
        this.products.set([product]);
        this.totalCount.set(1);
        this.queryStatus.set(ExternalProductQueryStatus.Found);
        this.viewStatus.set('results');
      } else {
        this.products.set([]);
        this.totalCount.set(0);
        this.queryStatus.set(ExternalProductQueryStatus.NotFound);
        this.viewStatus.set('empty');
      }
      return;
    }

    if (status === ExternalProductQueryStatus.NotFound) {
      this.products.set([]);
      this.totalCount.set(0);
      this.queryStatus.set(ExternalProductQueryStatus.NotFound);
      this.viewStatus.set('empty');
      return;
    }

    if (
      status === ExternalProductQueryStatus.RateLimitExceeded ||
      status === ExternalProductQueryStatus.ServiceUnavailable
    ) {
      this.products.set([]);
      this.totalCount.set(0);
      this.queryStatus.set(status);
      this.viewStatus.set('error');
      return;
    }

    this.handleNetworkError();
  }

  private handleSearchResponse(
    status: ExternalProductQueryStatus | undefined,
    items: ExternalProductDto[],
    total: number,
  ): void {
    if (status === ExternalProductQueryStatus.Found) {
      if (items.length > 0) {
        this.products.set(items);
        this.totalCount.set(total > 0 ? total : items.length);
        this.queryStatus.set(ExternalProductQueryStatus.Found);
        this.viewStatus.set('results');
      } else {
        this.products.set([]);
        this.totalCount.set(0);
        this.queryStatus.set(ExternalProductQueryStatus.NotFound);
        this.viewStatus.set('empty');
      }
      return;
    }

    if (status === ExternalProductQueryStatus.NotFound) {
      this.products.set([]);
      this.totalCount.set(0);
      this.queryStatus.set(ExternalProductQueryStatus.NotFound);
      this.viewStatus.set('empty');
      return;
    }

    if (
      status === ExternalProductQueryStatus.RateLimitExceeded ||
      status === ExternalProductQueryStatus.ServiceUnavailable
    ) {
      this.products.set([]);
      this.totalCount.set(0);
      this.queryStatus.set(status);
      this.viewStatus.set('error');
      return;
    }

    this.handleNetworkError();
  }

  private handleHttpError(err: unknown): void {
    if (this.isRateLimitError(err)) {
      this.products.set([]);
      this.totalCount.set(0);
      this.queryStatus.set(ExternalProductQueryStatus.RateLimitExceeded);
      this.viewStatus.set('error');
      return;
    }

    this.handleNetworkError();
  }

  private isRateLimitError(err: unknown): boolean {
    if (typeof err !== 'object' || err === null) {
      return false;
    }

    return (err as { status?: unknown }).status === 429;
  }

  private handleNetworkError(): void {
    this.products.set([]);
    this.totalCount.set(0);
    this.queryStatus.set(null);
    this.viewStatus.set('error');
  }

  onAddToPantry(productId: string): void {
    const trimmed = productId.trim();
    if (!trimmed) {
      return;
    }

    this.isDetailModalOpen.set(false);
    void this.router.navigate(['/pantry'], {
      queryParams: { addProductId: trimmed },
    });
  }
}
