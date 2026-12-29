import { toast } from "sonner";
import { getMyProfileWithETag,updateMyProfile } from "@/api/identity";
import i18n,{activeLanguage,changeLanguage,supportedLanguage} from "@/i18n";
import {ApiRequestError,isAbort,refreshAccessToken} from "@/lib/api-client";
import {queryClient} from "@/lib/query-client";
import {decodeJwt} from "./jwt";
import {tokenStore,sessionScope,sessionSignal} from "./token-store";

let sequence = 0;
let personalChoice = false;
let pending: ReturnType<typeof setTimeout>|undefined;
let tail = Promise.resolve();
let scope = sessionScope();
tokenStore.subscribe(() => {
  if (scope !== sessionScope()) {
    clearTimeout(pending);
    sequence++;
    personalChoice = false;
    scope = sessionScope();
  }
});

export async function loadProfileLanguage() {
  const signal = sessionSignal();
  if (personalChoice || decodeJwt(tokenStore.getAccessToken())?.act_sub ||
    supportedLanguage(new URLSearchParams(location.search).get("culture"))) return;
  try {
    const {profile} = await queryClient.fetchQuery({queryKey:[scope,"profile"],queryFn:getMyProfileWithETag,retry:false});
    const lang = supportedLanguage(profile.locale);
    if (!signal.aborted && !personalChoice && lang && lang !== activeLanguage()) await changeLanguage(lang,signal);
  } catch { /* Preference hydration is optional. */ }
}

async function saveLanguage(locale:string,ticket:number,signal:AbortSignal) {
  const valid = () => !signal.aborted && ticket === sequence;
  for (let attempt = 0; attempt < 2 && valid(); attempt++) {
    try {
      const {profile,etag} = await getMyProfileWithETag();
      if (!valid()) return;
      if (profile.locale !== locale) {
        await updateMyProfile({
          profile,expectedETag:etag,firstName:profile.firstName ?? null,lastName:profile.lastName ?? null,
          phoneNumber:profile.phoneNumber ?? null,locale,
        });
      }
      if (valid()) await queryClient.invalidateQueries({queryKey:[scope,"profile"]});
      if (valid() && tokenStore.getRefreshToken()) await refreshAccessToken().catch(() => {});
      return;
    } catch (error) {
      if (attempt === 0 && error instanceof ApiRequestError && error.status === 412) continue;
      if (valid() && !isAbort(error)) toast.error(i18n.t("language.saveFailed"),{description:i18n.t("language.saveFailedDetail")});
      return;
    }
  }
}

export async function chooseLanguage(locale:string) {
  const ticket = ++sequence;
  const signal = sessionSignal();
  const previous = activeLanguage();
  const before = personalChoice;
  personalChoice = true;
  if (!await changeLanguage(locale,signal)) {
    if (ticket === sequence) {
      personalChoice = before;
      toast.error(i18n.t("language.loadFailed"),{description:i18n.t("language.loadFailedDetail")});
    }
    return;
  }
  if (signal.aborted || ticket !== sequence || previous === activeLanguage() ||
      !scope || decodeJwt(tokenStore.getAccessToken())?.act_sub) return;
  clearTimeout(pending);
  pending = setTimeout(() => {
    tail = tail.then(() => saveLanguage(supportedLanguage(locale)!,ticket,signal));
  },250);
}
