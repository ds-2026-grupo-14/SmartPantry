import type { ItemCategory } from './item-category.enum';
import type { EntityDto } from '@abp/ng.core';

export interface CreateManualProductDto {
  barcode?: string | null;
  name: string;
  category: ItemCategory;
  brand?: string | null;
  quantity?: string | null;
  ingredients?: string | null;
  allergens?: string | null;
}

export interface CreateProductDto {
  barcode: string;
  name: string;
  category: ItemCategory;
  brand?: string | null;
  quantity?: string | null;
  ingredients?: string | null;
  allergens?: string | null;
  externalCategories?: string | null;
  imageUrl?: string | null;
  nutriScore?: string | null;
  novaGroup?: number | null;
}

export interface ProductDto extends EntityDto<string> {
  barcode?: string;
  name?: string;
  category?: ItemCategory;
  brand?: string | null;
  quantity?: string | null;
  ingredients?: string | null;
  allergens?: string | null;
  externalCategories?: string | null;
  imageUrl?: string | null;
  nutriScore?: string | null;
  novaGroup?: number | null;
}

export interface SaveExternalProductDto {
  barcode: string;
  name: string;
  category: ItemCategory;
  brand?: string | null;
  quantity?: string | null;
  ingredients?: string | null;
  allergens?: string | null;
  externalCategories?: string | null;
  imageUrl?: string | null;
  nutriScore?: string | null;
  novaGroup?: number | null;
}

export interface UpdateProductDto {
  name: string;
  category: ItemCategory;
  brand?: string | null;
  quantity?: string | null;
  ingredients?: string | null;
  allergens?: string | null;
  externalCategories?: string | null;
  imageUrl?: string | null;
  nutriScore?: string | null;
  novaGroup?: number | null;
}
