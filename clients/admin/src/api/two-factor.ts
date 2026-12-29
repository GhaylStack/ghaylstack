import { post } from "./transport"

export type TwoFactorEnrollmentResponse = {
    sharedKey: string;
    authenticatorUri: string;
};

export const enrollTwoFactor = () => post<TwoFactorEnrollmentResponse>("/identity/2fa/enroll")
export const verifyEnrollTwoFactor = (code: string) => post<{ success: boolean }>("/identity/2fa/verify", { code })
export const disableTwoFactor = (currentPassword: string) => post<{ success: boolean }>("/identity/2fa/disable", { currentPassword })
