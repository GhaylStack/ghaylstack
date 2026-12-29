import {useEffect} from "react";
import {RouterProvider} from "react-router-dom";
import {QueryClientProvider} from "@tanstack/react-query";
import {DirectionProvider} from "@radix-ui/react-direction";
import {useTranslation} from "react-i18next";
import {Toaster} from "sonner";
import {AuthProvider} from "./auth/auth-context";
import {ThemeProvider,useTheme} from "./components/theme/theme-provider";
import {queryClient} from "./lib/query-client";
import {isTenantDeactivatedError,type ApiRequestError} from "./lib/api-client";
import {router} from "./routes";

function Surface() {
  const {i18n} = useTranslation();
  const {resolved} = useTheme();
  useEffect(()=>{
    let navigating=false;
    const onDenied = (event:Event) => {
      const error = (event as CustomEvent<ApiRequestError>).detail;
      const to = isTenantDeactivatedError(error) ? "/tenant-deactivated":"/impersonation-ended";
      if (navigating || router.state.location.pathname===to) return;
      navigating=true;
      void router.navigate(to,{replace:true,state:{reason:error.problem?.reason}}).finally(()=>{navigating=false;});
    };
    window.addEventListener("dashboard:access-denied",onDenied);
    return ()=>window.removeEventListener("dashboard:access-denied",onDenied);
  },[]);
  return <DirectionProvider dir={i18n.dir()}>
    <AuthProvider><RouterProvider router={router}/></AuthProvider>
    <Toaster dir={i18n.dir()} theme={resolved} closeButton richColors/>
  </DirectionProvider>;
}
export function App() {
  return <QueryClientProvider client={queryClient}><ThemeProvider><Surface/></ThemeProvider></QueryClientProvider>;
}
