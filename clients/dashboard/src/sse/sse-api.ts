export type SseTokenResponse = {
    token: string;
};

import { send } from "@/api/http";
export function issueSseToken() { return send<SseTokenResponse>("POST","/sse/token"); }
