import { QueryClient } from "@tanstack/react-query";
import { ApiRequestError, isAbort } from "./api-client";
import { sessionScope, tokenStore } from "@/auth/token-store";
export const queryClient = new QueryClient({
  defaultOptions:{
    queries:{
      staleTime:30_000, refetchOnWindowFocus:false,
      retry:(tries,error) => tries < 2 && !isAbort(error) &&
        !(error instanceof ApiRequestError && [401,403,404].includes(error.status)),
    },
    mutations:{ retry:false },
  },
});
let previous = sessionScope();
tokenStore.subscribe(() => {
  if (previous !== sessionScope()) {
    previous = sessionScope();
    queryClient.clear();
  }
});
