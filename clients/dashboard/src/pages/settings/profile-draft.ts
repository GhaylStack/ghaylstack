import type {getMyProfileWithETag} from "@/api/identity";
export type Version = Awaited<ReturnType<typeof getMyProfileWithETag>>;
export function fields(value:Version) {
  return {firstName:value.profile.firstName ?? "",lastName:value.profile.lastName ?? "",phone:value.profile.phoneNumber ?? ""};
}
type Fields = ReturnType<typeof fields>;

// Keep only deliberate local changes when a newer edit version becomes available.
export function preserveEdits(original:Fields,draft:Fields,latest:Version):Fields {
  const updated = fields(latest);
  for(const key of Object.keys(updated) as (keyof Fields)[]) {
    if(original[key]!==draft[key]) updated[key]=draft[key];
  }
  return updated;
}
