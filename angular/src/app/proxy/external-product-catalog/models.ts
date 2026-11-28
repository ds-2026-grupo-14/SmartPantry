import type { DietaryVerificationStatus } from '../preferences/dietary-verification-status.enum';
import type { ExternalProductQueryStatus } from './external-product-query-status.enum';
import type { PagedResultDto } from '@abp/ng.core';

export interface DietaryEvaluationDto {
  verificationStatus?: DietaryVerificationStatus;
  matchedTerms?: string[];
  informationalMessage?: string | null;
}

export interface ExternalProductDto {
  barcode?: string;
  name?: string | null;
  category?: string | null;
  brand?: string | null;
  quantity?: string | null;
  ingredients?: string | null;
  allergens?: string | null;
  imageUrl?: string | null;
  nutriScore?: string | null;
  novaGroup?: number | null;
  internalProductId?: string | null;
  dietaryEvaluation?: DietaryEvaluationDto;
}

export interface ExternalProductResultDto {
  status?: ExternalProductQueryStatus;
  product?: ExternalProductDto | null;
}

export interface ExternalProductSearchResultDto {
  status?: ExternalProductQueryStatus;
  results?: PagedResultDto<ExternalProductDto>;
}

export interface GetExternalProductByBarcodeDto {
  barcode: string;
}

export interface SearchExternalProductsDto {
  query: string;
  skipCount?: number;
  maxResultCount?: number;
}
