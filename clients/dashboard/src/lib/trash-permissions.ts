type Grant = `Permissions.${string}`;

type TrashResourceV1 = {
  readonly key: string;
  readonly apiBase: `/${string}`;
  readonly list: Grant;
  readonly restore: Grant;
  readonly returnLink: Grant;
};

function sharedAccess<G extends Grant>(grant: G) {
  return { list: grant, restore: grant } as const;
}

// Highest priority first. Paths are relative to /api/v1.
const resources = [
  {
    key: "products",
    apiBase: "/catalog/products",
    ...sharedAccess("Permissions.Catalog.Products.Restore"),
    returnLink: "Permissions.Catalog.Products.View",
  },
  {
    key: "brands",
    apiBase: "/catalog/brands",
    ...sharedAccess("Permissions.Catalog.Brands.Restore"),
    returnLink: "Permissions.Catalog.Brands.View",
  },
  {
    key: "categories",
    apiBase: "/catalog/categories",
    ...sharedAccess("Permissions.Catalog.Categories.Restore"),
    returnLink: "Permissions.Catalog.Categories.View",
  },
  {
    key: "tickets",
    apiBase: "/tickets",
    ...sharedAccess("Permissions.Tickets.Restore"),
    returnLink: "Permissions.Tickets.View",
  },
  {
    key: "files",
    apiBase: "/files",
    list: "Permissions.Files.ViewTrash",
    restore: "Permissions.Files.Restore",
    returnLink: "Permissions.Files.Upload",
  },
] as const satisfies readonly TrashResourceV1[];

type Resource = (typeof resources)[number];
export type TrashTabKey = Resource["key"];

type ListGrants = {
  readonly [R in Resource as R["key"]]: R["list"];
};

// fromEntries loses the key/value correlation. Each unique key here is
// paired with the list grant from the very same row.
export const TRASH_TAB_PERMISSIONS = Object.freeze(
  Object.fromEntries(resources.map(({ key, list }) => [key, list] as const)) as ListGrants,
);

// Navigation needs any list grant. A file action also needs the restore grant.
export const ALL_TRASH_PERMISSIONS: readonly string[] = Object.freeze(
  resources.map(({ list }) => list),
);
