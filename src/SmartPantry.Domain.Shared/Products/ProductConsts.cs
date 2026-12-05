using System;
using System.Collections.Generic;
using System.Text;

namespace SmartPantry.Products;

public static class ProductConsts
{
    public const int MaxBarcodeLength = 32;
    public const int MaxNameLength = 128;
    public const int MaxBrandLength = 64;
    public const int MaxQuantityLength = 32;
    public const int MaxIngredientsLength = 1024;
    public const int MaxAllergensLength = 256;
    public const int MaxExternalCategoriesLength = 256;
    public const int MaxImageUrlLength = 512;
    public const int MaxNutriScoreLength = 1;
    public const int MinNovaGroup = 1;
    public const int MaxNovaGroup = 4;
    public const string ManualBarcodePrefix = "MANUAL-";
    public const int ManualBarcodeSuffixLength = 12;
}