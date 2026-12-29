import { type UserDto } from "@/api/identity";
export type UserDisplay = {
    name: string;
    handle?: string;
    imageUrl?: string;
    loading: boolean;
};
export type UserByUsername = {
    resolved: UserDto | null;
    loading: boolean;
    error: boolean;
};

import {useAccess} from "@/auth/use-auth";
import {getUserById,searchUsers} from "@/api/identity";
import {useData} from "@/hooks/data";
import {useTranslation} from "react-i18next";
export function userName(user?:UserDto|null) {
  return [user?.firstName,user?.lastName].filter(Boolean).join(" ").trim() || user?.userName || user?.email || user?.id || "";
}
export function useUserDisplay(userId:string|null|undefined):UserDisplay {
  const {t} = useTranslation();
  const can = useAccess();
  const query = useData(["users","display",userId],()=>getUserById(userId!),can("Users.View") && !!userId);
  return {
    name:userName(query.data) || userId || t("unknownUser"),
    handle:query.data?.userName,imageUrl:query.data?.imageUrl,loading:query.isLoading,
  };
}
export function useUserByUsername(username:string|null|undefined,enabled:boolean):UserByUsername {
  const can = useAccess();
  const name = username?.trim().toLowerCase();
  const query = useData(["users","lookup",name],()=>searchUsers({search:name,isActive:true}),can("Users.View") && enabled && !!name);
  return {resolved:query.data?.items.find(user=>user.isActive && user.userName?.toLowerCase()===name) ?? null,
    loading:query.isLoading,error:query.isError};
}
