import type { AuditedEntityDto, PagedAndSortedResultRequestDto } from '@abp/ng.core';
import type { ItemCategory } from '../products/item-category.enum';
import type { PantryItemState } from './pantry-item-state.enum';

export interface ConsumePantryItemDto {
  consumedDate?: string | null;
}

export interface CreatePantryItemDto {
  productId: string;
  quantity?: number | null;
  unit?: string | null;
  expirationDate?: string | null;
  privateNotes?: string | null;
}

export interface GetPantryListInput extends PagedAndSortedResultRequestDto {
  category?: ItemCategory | null;
  state?: PantryItemState | null;
  isExpired?: boolean | null;
}

export interface PantryItemDto extends AuditedEntityDto<string> {
  userId?: string;
  productId?: string;
  productName?: string;
  quantity?: number | null;
  unit?: string | null;
  expirationDate?: string | null;
  consumedDate?: string | null;
  state?: PantryItemState;
  privateNotes?: string | null;
  isExpired?: boolean;
  isExpiringSoon?: boolean;
  activeWarnings?: PantryWarningDto[];
}

export interface PantryWarningDto {
  id?: string;
  warningType?: string;
  message?: string;
  creationTime?: string;
}

export interface UpdatePantryItemDto {
  quantity?: number | null;
  unit?: string | null;
  expirationDate?: string | null;
  privateNotes?: string | null;
}
