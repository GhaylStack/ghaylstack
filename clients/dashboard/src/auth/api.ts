export type TokenResponse = {
    accessToken: string;
    refreshToken: string;
    accessTokenExpiresAt: string;
    refreshTokenExpiresAt: string;
};

import { ApiRequestError } from "@/lib/api-client";
import { send } from "@/api/http";
export function issueToken(input:{email:string;password:string;tenant:string;twoFactorCode?:string}) {
  const {tenant,...credentials} = input;
  return send<TokenResponse>("POST","/identity/token/issue",credentials,{
    skipAuth:true, headers:{tenant,"x-ghayl-app":"dashboard"},
  });
}
function challenge(error:unknown,code:string) {
  return error instanceof ApiRequestError && error.status === 401 && error.problem?.code === code;
}
export const isTwoFactorRequiredError = (error:unknown) => challenge(error,"Identity.TwoFactorRequired");
export const isTwoFactorInvalidError = (error:unknown) => challenge(error,"Identity.TwoFactorInvalid");
