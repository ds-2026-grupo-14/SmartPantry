import {
  AbstractControl,
  FormBuilder,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { ActivatedRoute, Router } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgbPaginationModule } from '@ng-bootstrap/ng-bootstrap';
import { Subscription, catchError, of, switchMap, tap } from 'rxjs';
import {
  ListService,
  LocalizationPipe,
  LocalizationService,
  PagedAndSortedResultRequestDto,
} from '@abp/ng.core';
import {
  Confirmation,
  ConfirmationService,
  ModalCloseDirective,
  ModalComponent,
} from '@abp/ng.theme.shared';
import {
  ConsumePantryItemDto,
  CreatePantryItemDto,
  GetPantryListInput,
  PantryItemDto,
  PantryItemState,
  PantryService,
  PantryWarningDto,
  UpdatePantryItemDto,
} from '../proxy/pantry';
import { ItemCategory, ProductDto, ProductService } from '../proxy/products';
import { MedicalDisclaimerComponent } from '../shared/components/medical-disclaimer/medical-disclaimer.component';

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

interface PresetUnitOption {
  readonly value: string;
  readonly labelKey: string;
  readonly aliases: ReadonlyArray<string>;
}

const MAX_UNIT_LENGTH = 32;
const MAX_PRIVATE_NOTES_LENGTH = 500;
const MAX_PRODUCTS_RESULT_COUNT = 1000;
const MIN_POSITIVE_QUANTITY = 0.01;
export const MAX_QUANTITY = 999_999_999_999.99;
const COLLAPSIBLE_NOTE_CHAR_LIMIT = 120;
const COLLAPSIBLE_NOTE_LINE_LIMIT = 3;
const EXPIRATION_WARNING_TYPE = 'Expiration';
const DIETARY_WARNING_TYPE = 'DietaryPreference';
const EXPIRED_WARNING_REGEX = /^Vencido el (\d{2}\/\d{2}\/\d{4})$/;
const EXPIRING_SOON_WARNING_REGEX = /^Próximo a vencer el (\d{2}\/\d{2}\/\d{4})$/;
const DIETARY_MATCH_WARNING_REGEX =
  /^Advertencia informativa: coincidencia detectada con sus preferencias:\s*(.+)$/;
const DIETARY_UNVERIFIABLE_WARNING_REGEX =
  /^No verificable:\s*faltan datos de ingredientes o alérgenos para contrastar con sus preferencias\.?$/;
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
    NgTemplateOutlet,
    MedicalDisclaimerComponent,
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
  private readonly localization = inject(LocalizationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly PantryItemState = PantryItemState;
  readonly maxUnitLength = MAX_UNIT_LENGTH;
  readonly maxPrivateNotesLength = MAX_PRIVATE_NOTES_LENGTH;
  readonly minPositiveQuantity = MIN_POSITIVE_QUANTITY;
  readonly maxQuantity = MAX_QUANTITY;
  readonly otherUnitOption = OTHER_UNIT_OPTION;
  readonly stateFilterOptions: ReadonlyArray<{ value: PantryItemState; labelKey: string }> = [
    { value: PantryItemState.Active, labelKey: '::Pantry:State:Active' },
    { value: PantryItemState.Consumed, labelKey: '::Pantry:State:Consumed' },
  ];
  readonly presetUnits: ReadonlyArray<PresetUnitOption> = [
    { value: 'Kg', labelKey: '::Pantry:Unit:Kg', aliases: ['kg'] },
    { value: 'g', labelKey: '::Pantry:Unit:G', aliases: ['g'] },
    { value: 'l', labelKey: '::Pantry:Unit:L', aliases: ['l'] },
    { value: 'ml', labelKey: '::Pantry:Unit:Ml', aliases: ['ml'] },
    { value: 'units', labelKey: '::Pantry:Unit:Units', aliases: ['unidades', 'units'] },
  ];
  readonly categoryOptions: ReadonlyArray<{ value: ItemCategory; labelKey: string }> = [
    { value: ItemCategory.Dairy, labelKey: '::Enum:ItemCategory.1' },
    { value: ItemCategory.Bakery, labelKey: '::Enum:ItemCategory.2' },
    { value: ItemCategory.Beverages, labelKey: '::Enum:ItemCategory.3' },
    { value: ItemCategory.CannedGoods, labelKey: '::Enum:ItemCategory.4' },
    { value: ItemCategory.DryGoods, labelKey: '::Enum:ItemCategory.5' },
    { value: ItemCategory.FruitsAndVegetables, labelKey: '::Enum:ItemCategory.6' },
    { value: ItemCategory.MeatAndFish, labelKey: '::Enum:ItemCategory.7' },
    { value: ItemCategory.Snacks, labelKey: '::Enum:ItemCategory.8' },
    { value: ItemCategory.Condiments, labelKey: '::Enum:ItemCategory.9' },
    { value: ItemCategory.Frozen, labelKey: '::Enum:ItemCategory.10' },
    { value: ItemCategory.Cleaning, labelKey: '::Enum:ItemCategory.11' },
    { value: ItemCategory.Pasta, labelKey: '::Enum:ItemCategory.13' },
    { value: ItemCategory.Other, labelKey: '::Enum:ItemCategory.12' },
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

  selectedCategory = signal<ItemCategory | null>(null);
  selectedState = signal<PantryItemState | null>(null);
  selectedExpired = signal<boolean | null>(null);
  selectedCategoryValue = computed(() =>
    this.selectedCategory() === null ? '' : String(this.selectedCategory()),
  );
  selectedStateValue = computed(() =>
    this.selectedState() === null ? '' : String(this.selectedState()),
  );
  selectedExpiredValue = computed(() =>
    this.selectedExpired() === null ? '' : String(this.selectedExpired()),
  );
  hasActiveFilters = computed(
    () =>
      this.selectedCategory() !== null ||
      this.selectedState() !== null ||
      this.selectedExpired() !== null,
  );
  hasActiveDietaryWarnings = computed(() =>
    this.pantryItems().some(item =>
      this.activeWarningsOf(item).some(w => w.warningType === DIETARY_WARNING_TYPE),
    ),
  );

  consumingItem = signal<PantryItemDto | undefined>(undefined);
  consumeForm = signal<FormGroup>(this.buildConsumeForm());
  isConsumeModalOpen = signal(false);
  isConsuming = signal(false);
  consumeServerError = signal<string | null>(null);
  isDeleting = signal(false);
  deleteError = signal<string | null>(null);

  private productsLoadSub?: Subscription;
  private pendingPreselectProductId: string | null = null;

  constructor() {
    this.list.maxResultCount = 10;

    this.list.query$
      .pipe(
        tap(() => {
          this.viewStatus.set('loading');
          this.deleteError.set(null);
        }),
        switchMap(query => {
          const baseQuery = query as PagedAndSortedResultRequestDto;
          const input: GetPantryListInput = {
            ...baseQuery,
            category: this.selectedCategory() ?? undefined,
            state: this.selectedState() ?? undefined,
            isExpired: this.selectedExpired() ?? undefined,
          };
          return this.pantryService.getList(input, { skipHandleError: true }).pipe(
            tap(res => {
              const items = res.items ?? [];
              const total = res.totalCount ?? 0;
              if (items.length === 0 && total > 0 && this.list.page > 0) {
                this.list.page = Math.max(0, Math.ceil(total / this.pageSize) - 1);
                return;
              }
              this.pantryItems.set(items);
              this.totalCount.set(total);
              this.viewStatus.set(total > 0 ? 'results' : 'empty');
            }),
            catchError(() => {
              this.viewStatus.set('error');
              return of(null);
            }),
          );
        }),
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

  onCategoryFilterChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.selectedCategory.set(value === '' ? null : (Number(value) as ItemCategory));
    this.applyFilters();
  }

  onStateFilterChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.selectedState.set(value === '' ? null : (Number(value) as PantryItemState));
    this.applyFilters();
  }

  onExpiredFilterChange(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.selectedExpired.set(value === '' ? null : value === 'true');
    this.applyFilters();
  }

  clearFilters(): void {
    if (!this.hasActiveFilters()) {
      return;
    }
    this.selectedCategory.set(null);
    this.selectedState.set(null);
    this.selectedExpired.set(null);
    this.applyFilters();
  }

  private applyFilters(): void {
    if (this.list.page > 0) {
      this.list.page = 0;
    } else {
      this.list.get();
    }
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

  parseWarningLocalization(warning: PantryWarningDto): { key: string; param?: string } | null {
    const raw = warning.message?.trim();
    if (!raw) {
      return null;
    }

    const type = warning.warningType?.trim();
    const checkExpiration = !type || type === EXPIRATION_WARNING_TYPE;
    const checkDietary = !type || type === DIETARY_WARNING_TYPE;

    if (checkExpiration) {
      const expiredMatch = EXPIRED_WARNING_REGEX.exec(raw);
      if (expiredMatch) {
        return { key: '::Pantry:Warning:ExpiredOn', param: expiredMatch[1] };
      }

      const expiringSoonMatch = EXPIRING_SOON_WARNING_REGEX.exec(raw);
      if (expiringSoonMatch) {
        return { key: '::Pantry:Warning:ExpiringSoonOn', param: expiringSoonMatch[1] };
      }
    }

    if (checkDietary) {
      const dietaryMatch = DIETARY_MATCH_WARNING_REGEX.exec(raw);
      if (dietaryMatch) {
        return { key: '::Pantry:Warning:DietaryMatch', param: dietaryMatch[1] };
      }

      if (DIETARY_UNVERIFIABLE_WARNING_REGEX.test(raw)) {
        return { key: '::Pantry:Warning:DietaryUnverifiable' };
      }
    }

    return null;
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

  presetUnitLabelKey(unitValue: string | null | undefined): string | null {
    return this.findPresetUnit(unitValue)?.labelKey ?? null;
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
    this.createForm.set(this.buildCreateForm());
    this.isCreateModalOpen.set(true);
    this.loadProducts();
  }

  onCreateModalVisibleChange(visible: boolean): void {
    if (!visible && this.isCreating()) {
      return;
    }
    this.isCreateModalOpen.set(visible);
    if (!visible) {
      this.productsLoadSub?.unsubscribe();
      this.pendingPreselectProductId = null;
      this.createServerError.set(null);
    }
  }

  onEditModalVisibleChange(visible: boolean): void {
    if (!visible && this.isSaving()) {
      return;
    }
    this.isModalOpen.set(visible);
    if (!visible) {
      this.serverError.set(null);
    }
  }

  onConsumeModalVisibleChange(visible: boolean): void {
    if (!visible && this.isConsuming()) {
      return;
    }
    this.isConsumeModalOpen.set(visible);
    if (!visible) {
      this.consumeServerError.set(null);
    }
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
    this.pantryService
      .create(input, { skipHandleError: true })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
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
        quantity: [null, [Validators.min(MIN_POSITIVE_QUANTITY), Validators.max(MAX_QUANTITY)]],
        unitSelection: [''],
        unit: ['', [Validators.maxLength(MAX_UNIT_LENGTH)]],
        expirationDate: [null, [calendarDateValidator]],
        privateNotes: ['', [Validators.maxLength(MAX_PRIVATE_NOTES_LENGTH)]],
      },
      { validators: customUnitGroupValidator },
    );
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

  private resolvePresetLocalizedText(preset: PresetUnitOption): string {
    const localized = this.localization.instant(preset.labelKey)?.trim();
    if (localized && localized !== preset.labelKey) {
      return localized;
    }
    return preset.value;
  }

  private findPresetUnit(unitValue: string | null | undefined): PresetUnitOption | undefined {
    const normalized = unitValue?.trim().toLowerCase();
    if (!normalized) {
      return undefined;
    }
    return this.presetUnits.find(
      preset =>
        preset.value.toLowerCase() === normalized ||
        preset.aliases.includes(normalized) ||
        this.resolvePresetLocalizedText(preset).toLowerCase() === normalized,
    );
  }

  private resolveUnitFormState(unitValue: string | null | undefined): {
    unitSelection: string;
    unit: string;
  } {
    const trimmed = unitValue?.trim() ?? '';
    if (!trimmed) {
      return { unitSelection: '', unit: '' };
    }
    const matched = this.findPresetUnit(trimmed);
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
    const matched = this.findPresetUnit(unitSelection);
    return matched ? this.resolvePresetLocalizedText(matched) : unitSelection;
  }

  edit(item: PantryItemDto) {
    if (!this.isActive(item)) {
      return;
    }
    this.selectedItem.set(item);
    this.serverError.set(null);
    const resolvedUnit = this.resolveUnitFormState(item.unit);
    this.form.set(
      this.fb.group(
        {
          quantity: [
            item.quantity ?? null,
            [Validators.min(MIN_POSITIVE_QUANTITY), Validators.max(MAX_QUANTITY)],
          ],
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
    this.pantryService
      .update(item.id, input, { skipHandleError: true })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.isSaving.set(false);
          this.isModalOpen.set(false);
          this.list.get();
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
        .pipe(takeUntilDestroyed(this.destroyRef))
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
    this.pantryService
      .consume(item.id, input, { skipHandleError: true })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          // El registro se conserva como historial (Regla de Negocio 6); recargamos para respetar orden y filtros.
          this.isConsuming.set(false);
          this.isConsumeModalOpen.set(false);
          this.list.get();
        },
        error: () => {
          this.isConsuming.set(false);
          this.consumeServerError.set('::Pantry:SaveError');
        },
      });
  }

  delete(item: PantryItemDto) {
    if (!item.id || this.isDeleting()) {
      return;
    }
    const id = item.id;
    this.confirmation
      .warn('::Pantry:DeleteConfirmationMessage', '::Pantry:DeleteConfirmationTitle')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(status => {
        if (status === Confirmation.Status.confirm) {
          if (this.isDeleting()) {
            return;
          }
          this.isDeleting.set(true);
          this.deleteError.set(null);
          this.pantryService
            .delete(id, { skipHandleError: true })
            .pipe(takeUntilDestroyed(this.destroyRef))
            .subscribe({
              next: () => {
                this.isDeleting.set(false);
                if (this.pantryItems().length === 1 && this.list.page > 0) {
                  this.list.page = this.list.page - 1;
                } else {
                  this.list.get();
                }
              },
              error: () => {
                this.isDeleting.set(false);
                this.deleteError.set('::Pantry:DeleteError');
              },
            });
        }
      });
  }
}
