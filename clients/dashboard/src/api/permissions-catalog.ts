import type { PermissionCatalogEntryDto } from "@/api/identity";
export type PermissionDescriptor = PermissionCatalogEntryDto;
export type PermissionGroup = {
    resource: string;
    permissions: PermissionDescriptor[];
};


export function groupPermissions(perms: PermissionDescriptor[]): PermissionGroup[] {
  const grouped = new Map<string,PermissionDescriptor[]>();
  for (const item of perms) {
    const list = grouped.get(item.resource) ?? [];
    list.push(item);
    grouped.set(item.resource,list);
  }
  return Array.from(grouped,([resource,permissions]) => ({resource,permissions}));
}
