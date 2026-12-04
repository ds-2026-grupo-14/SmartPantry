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
  CreatePantryItemDto,
  PantryItemDto,
  PantryItemState,
  PantryService,
  PantryWarningDto,
  UpdatePantryItemDto,
} from '../proxy/pantry';
import { ProductDto, ProductService } from '../proxy/products';

export type PantryViewStatus = 'loading' | 'error' | 'empty' | 'results';

interface CreatePantryFormValue {
  productId: string | null;
  quantity: number | string | null;
  unit: string | null;
  expirationDate: string | null;
  privateNotes: string | null;
}

interface EditPantryFormValue {
  quantity: number | string | null;
  unit: string | null;
  expirationDate: string | null;
  privateNotes: string | null;
}

const MAX_UNIT_LENGTH = 32;
const MAX_PRIVATE_NOTES_LENGTH = 500;
const MAX_PRODUCTS_RESULT_COUNT = 1000;
const COLLAPSIBLE_NOTE_CHAR_LIMIT = 120;
const COLLAPSIBLE_NOTE_LINE_LIMIT = 3;
const EXPIRATION_WARNING_TYPE = 'Expiration';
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
    this.createForm.set(this.buildCreateForm());
    this.isCreateModalOpen.set(true);
    this.loadProducts();
  }

  onCreateModalVisibleChange(visible: boolean): void {
    this.isCreateModalOpen.set(visible);
    if (!visible) {
      this.productsLoadSub?.unsubscribe();
      this.pendingPreselectProductId = null;
    }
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
      unit: raw.unit?.trim() ? raw.unit.trim() : null,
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
    return this.fb.group({
      productId: [{ value: '', disabled: true }, [Validators.required]],
      quantity: [null, [Validators.min(0)]],
      unit: ['', [Validators.maxLength(MAX_UNIT_LENGTH)]],
      expirationDate: [null, [calendarDateValidator]],
      privateNotes: ['', [Validators.maxLength(MAX_PRIVATE_NOTES_LENGTH)]],
    });
  }

  edit(item: PantryItemDto) {
    this.selectedItem.set(item);
    this.serverError.set(null);
    this.form.set(
      this.fb.group({
        quantity: [item.quantity ?? null, [Validators.min(0)]],
        unit: [item.unit ?? '', [Validators.maxLength(MAX_UNIT_LENGTH)]],
        expirationDate: [
          item.expirationDate ? item.expirationDate.substring(0, 10) : null,
          [calendarDateValidator],
        ],
        privateNotes: [item.privateNotes ?? '', [Validators.maxLength(MAX_PRIVATE_NOTES_LENGTH)]],
      }),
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
      unit: raw.unit?.trim() ? raw.unit.trim() : null,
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

  markAsConsumed(item: PantryItemDto) {
    if (!item.id) {
      return;
    }
    this.pantryService.consume(item.id).subscribe(updated => {
      // El registro se conserva como historial (Regla de Negocio 6); solo cambia su estado.
      this.pantryItems.update(items => items.map(i => (i.id === updated.id ? updated : i)));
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
