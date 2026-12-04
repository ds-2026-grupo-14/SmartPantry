import {
  AbstractControl,
  FormBuilder,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgbPaginationModule } from '@ng-bootstrap/ng-bootstrap';
import { Subscription, catchError, of, switchMap, tap } from 'rxjs';
import { ListService, LocalizationPipe, PagedAndSortedResultRequestDto } from '@abp/ng.core';
import {
  Confirmation,
  ConfirmationService,
  ModalCloseDirective,
  ModalComponent,
} from '@abp/ng.theme.shared';
import {
  ConsumePantryItemDto,
  CreatePantryItemDto,
  PantryItemDto,
  PantryItemState,
  PantryService,
  PantryWarningDto,
  UpdatePantryItemDto,
} from '../proxy/pantry';
import { CreateProductDto, ItemCategory, ProductDto, ProductService } from '../proxy/products';

export type PantryViewStatus = 'loading' | 'error' | 'empty' | 'results';

interface CreatePantryFormValue {
  productId: string | null;
  quantity: number | string | null;
  unitSelection: string | null;
  unit: string | null;
  expirationDate: string | null;
  privateNotes: string | null;
}

interface EditPantryFormValue {
  quantity: number | string | null;
  unitSelection: string | null;
  unit: string | null;
  expirationDate: string | null;
  privateNotes: string | null;
}

interface ConsumePantryFormValue {
  consumedDate: string | null;
}

interface NewProductFormValue {
  name: string | null;
  category: ItemCategory | string | null;
  brand: string | null;
  barcode: string | null;
}

const MAX_UNIT_LENGTH = 32;
const MAX_PRIVATE_NOTES_LENGTH = 500;
const MAX_PRODUCTS_RESULT_COUNT = 1000;
const MAX_PRODUCT_NAME_LENGTH = 128;
const MAX_PRODUCT_BRAND_LENGTH = 64;
const MAX_PRODUCT_BARCODE_LENGTH = 32;
const MIN_POSITIVE_QUANTITY = 0.01;
const COLLAPSIBLE_NOTE_CHAR_LIMIT = 120;
const COLLAPSIBLE_NOTE_LINE_LIMIT = 3;
const EXPIRATION_WARNING_TYPE = 'Expiration';
const OTHER_UNIT_OPTION = '__OTHER__';
const MIN_YEAR = 1900;
const MAX_YEAR = 2100;

/** Valida que el valor (yyyy-MM-dd) sea una fecha de calendario real y razonable. */
export function calendarDateValidator(control: AbstractControl): ValidationErrors | null {
  const value = control.value as string | null;
  if (!value) {
    return null;
  }
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) {
    return { invalidDate: true };
  }
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const date = new Date(year, month - 1, day);
  const isReal =
    date.getFullYear() === year && date.getMonth() === month - 1 && date.getDate() === day;
  return isReal && year >= MIN_YEAR && year <= MAX_YEAR ? null : { invalidDate: true };
}

/** Valida que una cadena no esté compuesta únicamente por espacios si tiene contenido. */
export function nonWhitespaceValidator(control: AbstractControl): ValidationErrors | null {
  const value = control.value as string | null;
  if (value === null || value === undefined || value === '') {
    return null;
  }
  return value.trim().length > 0 ? null : { whitespace: true };
}

/** Valida que cuando se elige la opción "Otra" unidad, se especifique texto no vacío. */
export function customUnitGroupValidator(group: AbstractControl): ValidationErrors | null {
  const selection = group.get('unitSelection')?.value as string | null;
  const customUnit = group.get('unit')?.value as string | null;
  if (selection === OTHER_UNIT_OPTION && !customUnit?.trim()) {
    return { customUnitRequired: true };
  }
  return null;
}

@Component({
  selector: 'app-pantry',
  templateUrl: './pantry.component.html',
  styleUrl: './pantry.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    NgbPaginationModule,
    ModalComponent,
    ModalCloseDirective,
    LocalizationPipe,
    DatePipe,
  ],
  providers: [ListService],
})
export class PantryComponent {
  readonly list = inject(ListService);
  private readonly pantryService = inject(PantryService);
  private readonly productService = inject(ProductService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly fb = inject(FormBuilder);
  private readonly confirmation = inject(ConfirmationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly PantryItemState = PantryItemState;
  readonly maxUnitLength = MAX_UNIT_LENGTH;
  readonly maxPrivateNotesLength = MAX_PRIVATE_NOTES_LENGTH;
  readonly maxProductNameLength = MAX_PRODUCT_NAME_LENGTH;
  readonly maxProductBrandLength = MAX_PRODUCT_BRAND_LENGTH;
  readonly maxProductBarcodeLength = MAX_PRODUCT_BARCODE_LENGTH;
  readonly minPositiveQuantity = MIN_POSITIVE_QUANTITY;
  readonly otherUnitOption = OTHER_UNIT_OPTION;
  readonly presetUnits: ReadonlyArray<{ value: string; labelKey: string }> = [
    { value: 'Kg', labelKey: '::Pantry:Unit:Kg' },
    { value: 'g', labelKey: '::Pantry:Unit:G' },
    { value: 'l', labelKey: '::Pantry:Unit:L' },
    { value: 'ml', labelKey: '::Pantry:Unit:Ml' },
    { value: 'unidades', labelKey: '::Pantry:Unit:Units' },
  ];
  readonly categoryOptions: ReadonlyArray<{ value: ItemCategory; labelKey: string }> = [
    { value: ItemCategory.Dairy, labelKey: '::Pantry:Category:Dairy' },
    { value: ItemCategory.Bakery, labelKey: '::Pantry:Category:Bakery' },
    { value: ItemCategory.Beverages, labelKey: '::Pantry:Category:Beverages' },
    { value: ItemCategory.CannedGoods, labelKey: '::Pantry:Category:CannedGoods' },
    { value: ItemCategory.DryGoods, labelKey: '::Pantry:Category:DryGoods' },
    { value: ItemCategory.FruitsAndVegetables, labelKey: '::Pantry:Category:FruitsAndVegetables' },
    { value: ItemCategory.MeatAndFish, labelKey: '::Pantry:Category:MeatAndFish' },
    { value: ItemCategory.Snacks, labelKey: '::Pantry:Category:Snacks' },
    { value: ItemCategory.Condiments, labelKey: '::Pantry:Category:Condiments' },
    { value: ItemCategory.Frozen, labelKey: '::Pantry:Category:Frozen' },
    { value: ItemCategory.Cleaning, labelKey: '::Pantry:Category:Cleaning' },
    { value: ItemCategory.Other, labelKey: '::Pantry:Category:Other' },
  ];

  viewStatus = signal<PantryViewStatus>('loading');
  pantryItems = signal<PantryItemDto[]>([]);
  totalCount = signal(0);
  selectedItem = signal<PantryItemDto | undefined>(undefined);
  form = signal<FormGroup>(new FormGroup({}));
  isModalOpen = signal(false);
  isSaving = signal(false);
  serverError = signal<string | null>(null);
  expandedNoteIds = signal<ReadonlySet<string>>(new Set());

  availableProducts = signal<ProductDto[]>([]);
  productsStatus = signal<PantryViewStatus>('loading');
  createForm = signal<FormGroup>(this.buildCreateForm());
  isCreateModalOpen = signal(false);
  isCreating = signal(false);
  createServerError = signal<string | null>(null);

  isNewProductPanelOpen = signal(false);
  isCreatingProduct = signal(false);
  newProductServerError = signal<string | null>(null);
  newProductForm = signal<FormGroup>(this.buildNewProductForm());

  consumingItem = signal<PantryItemDto | undefined>(undefined);
  consumeForm = signal<FormGroup>(this.buildConsumeForm());
  isConsumeModalOpen = signal(false);
  isConsuming = signal(false);
  consumeServerError = signal<string | null>(null);

  private productsLoadSub?: Subscription;
  private pendingPreselectProductId: string | null = null;

  constructor() {
    this.list.maxResultCount = 10;

    this.list.query$
      .pipe(
        tap(() => this.viewStatus.set('loading')),
        switchMap(query =>
          this.pantryService.getList(query as PagedAndSortedResultRequestDto, { skipHandleError: true }).pipe(
            tap(res => {
              this.pantryItems.set(res.items ?? []);
              this.totalCount.set(res.totalCount ?? 0);
              this.viewStatus.set((res.totalCount ?? 0) > 0 ? 'results' : 'empty');
            }),
            catchError(() => {
              this.viewStatus.set('error');
              return of(null);
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.route.queryParamMap
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(params => {
        const rawProductId = params.get('addProductId')?.trim();
        if (!rawProductId) {
          return;
        }
        this.openCreateModal(rawProductId);
        void this.router.navigate([], {
          relativeTo: this.route,
          queryParams: { addProductId: null },
          queryParamsHandling: 'merge',
          replaceUrl: true,
        });
      });

    this.list.get();
  }

  get currentPage(): number {
    return this.list.page + 1;
  }

  get pageSize(): number {
    return this.list.maxResultCount;
  }

  onPageChange(page: number) {
    this.list.page = page - 1;
  }

  retry() {
    this.list.get();
  }

  isActive(item: PantryItemDto): boolean {
    return item.state === PantryItemState.Active;
  }

  isConsumed(item: PantryItemDto): boolean {
    return item.state === PantryItemState.Consumed;
  }

  isItemExpired(item: PantryItemDto): boolean {
    return this.isActive(item) && item.isExpired === true;
  }

  isItemExpiringSoon(item: PantryItemDto): boolean {
    return this.isActive(item) && !this.isItemExpired(item) && item.isExpiringSoon === true;
  }

  isItemValidExpiration(item: PantryItemDto): boolean {
    return (
      this.isActive(item) &&
      Boolean(item.expirationDate) &&
      !this.isItemExpired(item) &&
      !this.isItemExpiringSoon(item)
    );
  }

  activeWarningsOf(item: PantryItemDto): PantryWarningDto[] {
    return (item.activeWarnings ?? []).filter(w => Boolean(w.message?.trim()));
  }

  isExpirationWarning(warning: PantryWarningDto): boolean {
    return warning.warningType === EXPIRATION_WARNING_TYPE;
  }

  hasPrivateNotes(item: PantryItemDto): boolean {
    return Boolean(item.privateNotes?.trim());
  }

  isNoteExpanded(itemId: string | undefined): boolean {
    return Boolean(itemId && this.expandedNoteIds().has(itemId));
  }

  toggleNoteExpansion(itemId: string | undefined): void {
    if (!itemId) {
      return;
    }
    this.expandedNoteIds.update(current => {
      const next = new Set(current);
      if (next.has(itemId)) {
        next.delete(itemId);
      } else {
        next.add(itemId);
      }
      return next;
    });
  }

  isCollapsibleNote(notes: string | null | undefined): boolean {
    if (!notes) {
      return false;
    }
    return (
      notes.length > COLLAPSIBLE_NOTE_CHAR_LIMIT ||
      notes.split(/\r?\n/).length > COLLAPSIBLE_NOTE_LINE_LIMIT
    );
  }

  stateKey(item: PantryItemDto): string {
    switch (item.state) {
      case PantryItemState.Consumed:
        return '::Pantry:State:Consumed';
      case PantryItemState.Discarded:
        return '::Pantry:State:Discarded';
      default:
        return '::Pantry:State:Active';
    }
  }

  hasValue(value: unknown): boolean {
    return value !== null && value !== undefined && value !== '';
  }

  get createNotesLength(): number {
    const value = this.createForm().get('privateNotes')?.value;
    return typeof value === 'string' ? value.length : 0;
  }

  get editNotesLength(): number {
    const value = this.form().get('privateNotes')?.value;
    return typeof value === 'string' ? value.length : 0;
  }

  productOptionLabel(product: ProductDto): string {
    const name = product.name?.trim() ?? '';
    const brand = product.brand?.trim() ?? '';
    return brand ? `${name} — ${brand}` : name;
  }

  openCreateModal(preselectProductId?: string): void {
    this.pendingPreselectProductId = preselectProductId?.trim() || null;
    this.createServerError.set(null);
    this.isNewProductPanelOpen.set(false);
    this.newProductServerError.set(null);
    this.newProductForm.set(this.buildNewProductForm());
    this.createForm.set(this.buildCreateForm());
    this.isCreateModalOpen.set(true);
    this.loadProducts();
  }

  onCreateModalVisibleChange(visible: boolean): void {
    this.isCreateModalOpen.set(visible);
    if (!visible) {
      this.productsLoadSub?.unsubscribe();
      this.pendingPreselectProductId = null;
      this.isNewProductPanelOpen.set(false);
      this.newProductServerError.set(null);
    }
  }

  toggleNewProductPanel(): void {
    const next = !this.isNewProductPanelOpen();
    this.isNewProductPanelOpen.set(next);
    this.newProductServerError.set(null);
    if (next) {
      this.newProductForm.set(this.buildNewProductForm());
    }
  }

  generateInternalBarcode(): void {
    this.newProductForm().get('barcode')?.setValue(this.buildLocalBarcode());
  }

  submitNewProduct(): void {
    const form = this.newProductForm();
    if (form.invalid || this.isCreatingProduct()) {
      form.markAllAsTouched();
      return;
    }

    const raw = form.getRawValue() as NewProductFormValue;
    const trimmedBarcode = raw.barcode?.trim();
    const dto: CreateProductDto = {
      name: (raw.name ?? '').trim(),
      category: Number(raw.category) as ItemCategory,
      brand: raw.brand?.trim() ? raw.brand.trim() : null,
      barcode: trimmedBarcode || this.buildLocalBarcode(),
    };

    this.isCreatingProduct.set(true);
    this.newProductServerError.set(null);
    this.productService.create(dto, { skipHandleError: true }).subscribe({
      next: created => {
        this.isCreatingProduct.set(false);
        this.availableProducts.update(items => {
          const filtered = items.filter(p => p.id !== created.id);
          return [...filtered, created].sort((a, b) =>
            (a.name ?? '').localeCompare(b.name ?? '', undefined, { sensitivity: 'base' }),
          );
        });
        this.productsStatus.set('results');
        const productControl = this.createForm().get('productId');
        productControl?.enable({ emitEvent: false });
        if (created.id) {
          productControl?.setValue(created.id);
          productControl?.markAsTouched();
        }
        this.isNewProductPanelOpen.set(false);
      },
      error: () => {
        this.isCreatingProduct.set(false);
        this.newProductServerError.set('::Pantry:NewProduct:SaveError');
      },
    });
  }

  onUnitSelectionChange(formGroup: FormGroup): void {
    const selection = formGroup.get('unitSelection')?.value as string | null;
    if (selection !== OTHER_UNIT_OPTION) {
      formGroup.get('unit')?.setValue('', { emitEvent: false });
    }
  }

  isOtherUnitSelected(formGroup: FormGroup): boolean {
    return formGroup.get('unitSelection')?.value === OTHER_UNIT_OPTION;
  }

  loadProducts(): void {
    this.productsLoadSub?.unsubscribe();
    this.productsStatus.set('loading');
    this.createForm().get('productId')?.disable({ emitEvent: false });

    this.productsLoadSub = this.productService
      .getList(
        {
          skipCount: 0,
          maxResultCount: MAX_PRODUCTS_RESULT_COUNT,
          sorting: 'name asc',
        },
        { skipHandleError: true },
      )
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: res => {
          const items = res.items ?? [];
          this.availableProducts.set(items);
          if (items.length === 0) {
            this.productsStatus.set('empty');
            this.pendingPreselectProductId = null;
            return;
          }

          this.productsStatus.set('results');
          const productControl = this.createForm().get('productId');
          productControl?.enable({ emitEvent: false });

          if (this.pendingPreselectProductId) {
            const targetId = this.pendingPreselectProductId.toLowerCase();
            const matched = items.find(p => p.id?.toLowerCase() === targetId);
            if (matched?.id) {
              productControl?.setValue(matched.id, { emitEvent: false });
            }
            this.pendingPreselectProductId = null;
          }
        },
        error: () => {
          this.availableProducts.set([]);
          this.productsStatus.set('error');
          this.pendingPreselectProductId = null;
        },
      });
  }

  submitCreate(): void {
    const form = this.createForm();
    if (form.invalid || this.productsStatus() !== 'results' || this.isCreating()) {
      form.markAllAsTouched();
      return;
    }

    const raw = form.getRawValue() as CreatePantryFormValue;
    const input: CreatePantryItemDto = {
      productId: (raw.productId ?? '').trim(),
      quantity: this.hasValue(raw.quantity) ? Number(raw.quantity) : null,
      unit: this.extractUnitValue(raw.unitSelection, raw.unit),
      expirationDate: raw.expirationDate || null,
      privateNotes: raw.privateNotes?.trim() ? raw.privateNotes.trim() : null,
    };

    this.isCreating.set(true);
    this.createServerError.set(null);
    this.pantryService.create(input, { skipHandleError: true }).subscribe({
      next: () => {
        this.isCreating.set(false);
        this.isCreateModalOpen.set(false);
        if (this.list.page > 0) {
          this.list.page = 0;
        } else {
          this.list.get();
        }
      },
      error: () => {
        // Se conservan los datos ingresados en el formulario ante el rechazo del servidor.
        this.isCreating.set(false);
        this.createServerError.set('::Pantry:SaveError');
      },
    });
  }

  private buildCreateForm(): FormGroup {
    return this.fb.group(
      {
        productId: [{ value: '', disabled: true }, [Validators.required]],
        quantity: [null, [Validators.min(MIN_POSITIVE_QUANTITY)]],
        unitSelection: [''],
        unit: ['', [Validators.maxLength(MAX_UNIT_LENGTH)]],
        expirationDate: [null, [calendarDateValidator]],
        privateNotes: ['', [Validators.maxLength(MAX_PRIVATE_NOTES_LENGTH)]],
      },
      { validators: customUnitGroupValidator },
    );
  }

  private buildNewProductForm(): FormGroup {
    return this.fb.group({
      name: [
        '',
        [Validators.required, nonWhitespaceValidator, Validators.maxLength(MAX_PRODUCT_NAME_LENGTH)],
      ],
      category: [null as ItemCategory | null, [Validators.required]],
      brand: ['', [Validators.maxLength(MAX_PRODUCT_BRAND_LENGTH)]],
      barcode: ['', [Validators.maxLength(MAX_PRODUCT_BARCODE_LENGTH)]],
    });
  }

  private buildConsumeForm(): FormGroup {
    return this.fb.group({
      consumedDate: [this.todayLocalIso(), [Validators.required, calendarDateValidator]],
    });
  }

  private todayLocalIso(): string {
    const now = new Date();
    const year = now.getFullYear();
    const month = String(now.getMonth() + 1).padStart(2, '0');
    const day = String(now.getDate()).padStart(2, '0');
    return `${year}-${month}-${day}`;
  }

  private buildLocalBarcode(): string {
    const timestampPart = Date.now().toString(36).toUpperCase();
    const randomPart = Math.random().toString(36).substring(2, 6).toUpperCase();
    return `LOCAL-${timestampPart}-${randomPart}`.slice(0, MAX_PRODUCT_BARCODE_LENGTH);
  }

  private resolveUnitFormState(unitValue: string | null | undefined): {
    unitSelection: string;
    unit: string;
  } {
    const trimmed = unitValue?.trim() ?? '';
    if (!trimmed) {
      return { unitSelection: '', unit: '' };
    }
    const matched = this.presetUnits.find(
      preset => preset.value.toLowerCase() === trimmed.toLowerCase(),
    );
    if (matched) {
      return { unitSelection: matched.value, unit: '' };
    }
    return { unitSelection: OTHER_UNIT_OPTION, unit: trimmed };
  }

  private extractUnitValue(
    unitSelection: string | null,
    customUnit: string | null,
  ): string | null {
    if (!unitSelection) {
      return null;
    }
    if (unitSelection === OTHER_UNIT_OPTION) {
      const trimmed = customUnit?.trim();
      return trimmed ? trimmed : null;
    }
    return unitSelection;
  }

  edit(item: PantryItemDto) {
    this.selectedItem.set(item);
    this.serverError.set(null);
    const resolvedUnit = this.resolveUnitFormState(item.unit);
    this.form.set(
      this.fb.group(
        {
          quantity: [item.quantity ?? null, [Validators.min(MIN_POSITIVE_QUANTITY)]],
          unitSelection: [resolvedUnit.unitSelection],
          unit: [resolvedUnit.unit, [Validators.maxLength(MAX_UNIT_LENGTH)]],
          expirationDate: [
            item.expirationDate ? item.expirationDate.substring(0, 10) : null,
            [calendarDateValidator],
          ],
          privateNotes: [item.privateNotes ?? '', [Validators.maxLength(MAX_PRIVATE_NOTES_LENGTH)]],
        },
        { validators: customUnitGroupValidator },
      ),
    );
    this.isModalOpen.set(true);
  }

  save() {
    const form = this.form();
    const item = this.selectedItem();
    if (!item?.id || form.invalid || this.isSaving()) {
      form.markAllAsTouched();
      return;
    }

    const raw = form.getRawValue() as EditPantryFormValue;
    const input: UpdatePantryItemDto = {
      quantity: this.hasValue(raw.quantity) ? Number(raw.quantity) : null,
      unit: this.extractUnitValue(raw.unitSelection, raw.unit),
      expirationDate: raw.expirationDate || null,
      privateNotes: raw.privateNotes?.trim() ? raw.privateNotes.trim() : null,
    };

    this.isSaving.set(true);
    this.serverError.set(null);
    this.pantryService.update(item.id, input, { skipHandleError: true }).subscribe({
      next: updated => {
        this.pantryItems.update(items => items.map(i => (i.id === updated.id ? updated : i)));
        this.isSaving.set(false);
        this.isModalOpen.set(false);
      },
      error: () => {
        // Se conservan los datos ingresados en el formulario ante el rechazo del servidor.
        this.isSaving.set(false);
        this.serverError.set('::Pantry:SaveError');
      },
    });
  }

  markAsConsumed(item: PantryItemDto): void {
    if (!item.id) {
      return;
    }
    if (this.isItemExpired(item)) {
      this.confirmation
        .warn('::Pantry:ConsumeExpiredWarningMessage', '::Pantry:ConsumeExpiredWarningTitle')
        .subscribe(status => {
          if (status === Confirmation.Status.confirm) {
            this.openConsumeModal(item);
          }
        });
      return;
    }
    this.openConsumeModal(item);
  }

  openConsumeModal(item: PantryItemDto): void {
    this.consumingItem.set(item);
    this.consumeServerError.set(null);
    this.consumeForm.set(this.buildConsumeForm());
    this.isConsumeModalOpen.set(true);
  }

  submitConsume(): void {
    const form = this.consumeForm();
    const item = this.consumingItem();
    if (!item?.id || form.invalid || this.isConsuming()) {
      form.markAllAsTouched();
      return;
    }

    const raw = form.getRawValue() as ConsumePantryFormValue;
    const input: ConsumePantryItemDto = {
      consumedDate: raw.consumedDate || null,
    };

    this.isConsuming.set(true);
    this.consumeServerError.set(null);
    this.pantryService.consume(item.id, input, { skipHandleError: true }).subscribe({
      next: updated => {
        // El registro se conserva como historial (Regla de Negocio 6); solo cambia su estado.
        this.pantryItems.update(items => items.map(i => (i.id === updated.id ? updated : i)));
        this.isConsuming.set(false);
        this.isConsumeModalOpen.set(false);
      },
      error: () => {
        this.isConsuming.set(false);
        this.consumeServerError.set('::Pantry:SaveError');
      },
    });
  }

  delete(item: PantryItemDto) {
    if (!item.id) {
      return;
    }
    const id = item.id;
    this.confirmation
      .warn('::Pantry:DeleteConfirmationMessage', '::Pantry:DeleteConfirmationTitle')
      .subscribe(status => {
        if (status === Confirmation.Status.confirm) {
          this.pantryService.delete(id).subscribe(() => {
            if (this.pantryItems().length === 1 && this.list.page > 0) {
              this.list.page = this.list.page - 1;
            } else {
              this.list.get();
            }
          });
        }
      });
  }
}
