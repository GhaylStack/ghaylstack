export type PagedResponse<T> = {
    items: T[];
    pageNumber: number;
    pageSize: number;
    totalCount: number;
    totalPages: number;
    hasNext: boolean;
    hasPrevious: boolean;
};
export type BrandDto = {
    id: string;
    name: string;
    slug: string;
    description?: string | null;
    logoUrl?: string | null;
    createdAtUtc: string;
    updatedAtUtc?: string | null;
    deletedOnUtc?: string | null;
    deletedBy?: string | null;
};
export type SearchBrandsParams = {
    search?: string;
    pageNumber?: number;
    pageSize?: number;
    sortBy?: string;
    sortDir?: "asc" | "desc";
};
export type CreateBrandInput = {
    name: string;
    description?: string | null;
    logoUrl?: string | null;
};
export type UpdateBrandInput = {
    brandId: string;
    name: string;
    description?: string | null;
    logoUrl?: string | null;
};
export type CategoryDto = {
    id: string;
    name: string;
    slug: string;
    description?: string | null;
    parentCategoryId?: string | null;
    createdAtUtc: string;
    updatedAtUtc?: string | null;
    deletedOnUtc?: string | null;
    deletedBy?: string | null;
};
export type CategoryTreeNodeDto = {
    id: string;
    name: string;
    slug: string;
    description?: string | null;
    children: CategoryTreeNodeDto[];
};
export type SearchCategoriesParams = {
    search?: string;
    parentCategoryId?: string | null;
    pageNumber?: number;
    pageSize?: number;
    sortBy?: string;
    sortDir?: "asc" | "desc";
};
export type CreateCategoryInput = {
    name: string;
    description?: string | null;
    parentCategoryId?: string | null;
};
export type UpdateCategoryInput = {
    categoryId: string;
    name: string;
    description?: string | null;
    parentCategoryId?: string | null;
};
export type MoneyDto = {
    amount: number;
    currency: string;
};
export type ProductImageDto = {
    id: string;
    fileAssetId?: string | null;
    url: string;
    isThumbnail: boolean;
    sortOrder: number;
    createdAtUtc: string;
};
export type ProductDto = {
    id: string;
    sku: string;
    name: string;
    slug: string;
    description?: string | null;
    brandId: string;
    categoryId: string;
    price: MoneyDto;
    stock: number;
    isActive: boolean;
    thumbnailUrl?: string | null;
    images: ProductImageDto[];
    createdAtUtc: string;
    updatedAtUtc?: string | null;
    deletedOnUtc?: string | null;
    deletedBy?: string | null;
};
export type SearchProductsParams = {
    search?: string;
    brandId?: string | null;
    categoryId?: string | null;
    isActive?: boolean | null;
    pageNumber?: number;
    pageSize?: number;
    sortBy?: string;
    sortDir?: "asc" | "desc";
};
export type CreateProductInput = {
    sku: string;
    name: string;
    description?: string | null;
    brandId: string;
    categoryId: string;
    priceAmount: number;
    priceCurrency: string;
    stock: number;
};
export type UpdateProductInput = {
    productId: string;
    name: string;
    description?: string | null;
    brandId: string;
    categoryId: string;
    isActive: boolean;
};
export type ChangeProductPriceInput = {
    productId: string;
    amount: number;
    currency: string;
};
export type AdjustProductStockInput = {
    productId: string;
    delta: number;
};

import { get, id as encode, params as query, send } from "./http";
const images = (productId:string) => "/catalog/products/"+encode(productId)+"/images";
export function searchBrands(params?: SearchBrandsParams): Promise<PagedResponse<BrandDto>> {
  return get("/catalog/brands" + query({pageNumber:1, pageSize:20, ...params}));
}

export function getBrandById(id: string): Promise<BrandDto> {
  return get("/catalog/brands/" + encode(id));
}

export function createBrand(input: CreateBrandInput): Promise<string> {
  return send("POST", "/catalog/brands", input);
}

export function updateBrand(input: UpdateBrandInput): Promise<string> {
  return send("PUT", "/catalog/brands/" + encode(input.brandId), input);
}

export function deleteBrand(id: string): Promise<void> {
  return send("DELETE", "/catalog/brands/" + encode(id));
}

export function searchCategories(params?: SearchCategoriesParams): Promise<PagedResponse<CategoryDto>> {
  return get("/catalog/categories" + query({pageNumber:1, pageSize:50, ...params}));
}

export async function getCategoryTree(): Promise<CategoryTreeNodeDto[]> {
  const data = await get<CategoryTreeNodeDto[] | PagedResponse<CategoryTreeNodeDto>>("/catalog/categories/tree");
  return Array.isArray(data) ? data : data.items;
}

export function getCategoryById(id: string): Promise<CategoryDto> {
  return get("/catalog/categories/" + encode(id));
}

export function createCategory(input: CreateCategoryInput): Promise<string> {
  return send("POST", "/catalog/categories", input);
}

export function updateCategory(input: UpdateCategoryInput): Promise<string> {
  return send("PUT", "/catalog/categories/" + encode(input.categoryId), input);
}

export function deleteCategory(id: string): Promise<void> {
  return send("DELETE", "/catalog/categories/" + encode(id));
}

export function searchProducts(params?: SearchProductsParams): Promise<PagedResponse<ProductDto>> {
  return get("/catalog/products" + query({pageNumber:1, pageSize:20, ...params}));
}

export function getProductById(id: string): Promise<ProductDto> {
  return get("/catalog/products/" + encode(id));
}

export function createProduct(input: CreateProductInput): Promise<string> {
  return send("POST", "/catalog/products", input);
}

export function updateProduct(input: UpdateProductInput): Promise<string> {
  return send("PUT", "/catalog/products/" + encode(input.productId), input);
}

export function addProductImage(productId: string, input: {
    fileAssetId?: string | null;
    url: string;
}): Promise<ProductImageDto> {
  return send("POST", images(productId), input);
}

export function removeProductImage(productId: string, imageId: string): Promise<void> {
  return send("DELETE", images(productId)+"/"+encode(imageId));
}

export function setProductThumbnail(productId: string, imageId: string): Promise<void> {
  return send("PUT", images(productId)+"/"+encode(imageId)+"/thumbnail");
}

export function changeProductPrice(input: ChangeProductPriceInput): Promise<string> {
  return send("PATCH", "/catalog/products/"+encode(input.productId)+"/price", input);
}

export function adjustProductStock(input: AdjustProductStockInput): Promise<{
    stock: number;
}> {
  return send("PATCH", "/catalog/products/"+encode(input.productId)+"/stock", input);
}

export function deleteProduct(id: string): Promise<void> {
  return send("DELETE", "/catalog/products/" + encode(id));
}

export function listTrashedBrands(pageNumber?: number, pageSize?: number): Promise<PagedResponse<BrandDto>> {
  return get("/catalog/brands/trash" + query({pageNumber: pageNumber ?? 1, pageSize: pageSize ?? 20}));
}

export function restoreBrand(id: string): Promise<string> {
  return send("POST", "/catalog/brands/" + encode(id) + "/restore");
}

export function listTrashedCategories(pageNumber?: number, pageSize?: number): Promise<PagedResponse<CategoryDto>> {
  return get("/catalog/categories/trash" + query({pageNumber: pageNumber ?? 1, pageSize: pageSize ?? 20}));
}

export function restoreCategory(id: string): Promise<string> {
  return send("POST", "/catalog/categories/" + encode(id) + "/restore");
}

export function listTrashedProducts(pageNumber?: number, pageSize?: number): Promise<PagedResponse<ProductDto>> {
  return get("/catalog/products/trash" + query({pageNumber: pageNumber ?? 1, pageSize: pageSize ?? 20}));
}

export function restoreProduct(id: string): Promise<string> {
  return send("POST", "/catalog/products/" + encode(id) + "/restore");
}
