export const TRASH_TAB_PERMISSIONS = {
  products: "Permissions.Catalog.Products.Restore",
  brands: "Permissions.Catalog.Brands.Restore",
  categories: "Permissions.Catalog.Categories.Restore",
  tickets: "Permissions.Tickets.Restore",
  files: "Permissions.Files.ViewTrash",
} as const;
export type TrashTabKey = keyof typeof TRASH_TAB_PERMISSIONS;
export const ALL_TRASH_PERMISSIONS: readonly string[] = Object.values(TRASH_TAB_PERMISSIONS);
