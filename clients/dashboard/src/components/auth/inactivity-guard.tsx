import {env} from "@/env";
import {markSignedOut} from "@/auth/inactivity";
import {useAuth} from "@/auth/use-auth";
import {useInactivityTimeout} from "@/auth/use-inactivity-timeout";
import {InactivityDialog} from "./inactivity-dialog";
export function InactivityGuard() {
  const {isAuthenticated,logout} = useAuth();
  const state = useInactivityTimeout({
    enabled:isAuthenticated,idleMs:env.inactivityIdleMs,warningMs:env.inactivityWarningMs,
    onExpire:() => {markSignedOut("inactivity"); logout();},
  });
  return <InactivityDialog open={state.phase === "warning"} secondsLeft={state.secondsLeft}
    totalSeconds={Math.ceil(env.inactivityWarningMs/1000)} onStay={state.dismiss} onSignOut={logout}/>;
}
