import {lazy,Suspense,type ComponentType} from "react";
import {createBrowserRouter,Navigate,type RouteObject} from "react-router-dom";
import {ProtectedRoute} from "./auth/protected-route";
import {useAuth,useAccess} from "./auth/use-auth";
import {AppShell} from "./components/layout/app-shell";
import {navigation} from "./components/layout/nav-data";
import {RouteError} from "./components/route-error";
import {Busy,Denied} from "./components/shared";
import {loadNamespaces,type LazyNamespace} from "./i18n";

const loaders = import.meta.glob<Record<string,ComponentType>>("./pages/**/*.tsx");
function page(path:string,file:string,name:string,labels:LazyNamespace[]=[],link?:string) {
  const Page = lazy(async ()=>{
    const [module] = await Promise.all([loaders["./pages/"+file+".tsx"](),loadNamespaces(labels)]);
    return {default:module[name]};
  });
  function Guard() {
    const {user} = useAuth();
    const can = useAccess();
    if (link && !navigation(user?.permissions ?? []).some(item=>item.to===link)) return <Denied/>;
    if (file==="settings/branding" && !(can("Tenants.ViewTheme") && can("Tenants.UpdateTheme"))) return <Denied/>;
    return <Suspense fallback={<Busy/>}><Page/></Suspense>;
  }
  return {path,Component:Guard,errorElement:<RouteError/>};
}
const redirect = (path:string,to:string):RouteObject=>({path,element:<Navigate replace to={to}/>});
const protectedPages:RouteObject[] = [
  page("/","overview","OverviewPage",["overview","subscription","audits","health","settings"]),
  page("/activity","activity","ActivityPage",["activity","audits"]),
  page("/chat/:channelId?","chat/chat-page","ChatPage",["chat","tickets","files"],"/chat"),
  page("/files","files/my-files","MyFilesPage",["files"],"/files"),
  page("/reports","reports/reports","ReportsPage",["reports","tickets"],"/reports"),
  page("/subscription","subscription","SubscriptionPage",["subscription"],"/subscription"),
  page("/wallet","wallet","WalletPage",["subscription"],"/wallet"),
  page("/invoices","invoices","InvoicesPage",["subscription"],"/invoices"),
  page("/invoices/:id","invoice-detail","InvoiceDetailPage",["subscription"],"/invoices"),
  page("/organizations","organizations/page","OrganizationsPage",["organizations","tickets"],"/organizations"),
  page("/organizations/types","organizations/page","OrganizationsPage",["organizations","tickets"],"/organizations"),
  page("/organizations/units/:unitId/:section?","organizations/page","OrganizationsPage",["organizations","tickets"],"/organizations"),
  page("/workflows/:section/:id?","workflows/page","WorkflowsPage",["workflows","tickets","files"]),
  redirect("/catalog","/catalog/brands"),
  page("/catalog/brands","catalog/brands","BrandsPage",["catalog"],"/catalog/brands"),
  page("/catalog/categories","catalog/categories","CategoriesPage",["catalog"],"/catalog/categories"),
  page("/catalog/products","catalog/products","ProductsPage",["catalog"],"/catalog/products"),
  page("/catalog/products/:productId","catalog/product-detail","ProductDetailPage",["catalog","files"],"/catalog/products"),
  page("/tickets","tickets/tickets","TicketsPage",["tickets"],"/tickets"),
  page("/tickets/:ticketId","tickets/ticket-detail","TicketDetailPage",["tickets"],"/tickets"),
  redirect("/identity","/identity/users"),
  page("/identity/users","identity/users","UsersPage",["identity"],"/identity/users"),
  page("/identity/users/:userId","identity/user-detail","UserDetailPage",["identity","system","settings"],"/identity/users"),
  page("/identity/roles","identity/roles","RolesPage",["identity"],"/identity/roles"),
  page("/identity/roles/:roleId","identity/role-detail","RoleDetailPage",["identity"],"/identity/roles"),
  page("/identity/groups","identity/groups","GroupsPage",["identity"],"/identity/groups"),
  page("/identity/groups/:groupId","identity/group-detail","GroupDetailPage",["identity","tickets"],"/identity/groups"),
  page("/system/audits","audits","AuditsPage",["audits","reports"],"/system/audits"),
  page("/system/health","health","HealthPage",["health"]),
  page("/system/sessions","system/sessions","SessionsPage",["system","settings"],"/system/sessions"),
  page("/system/trash","system/trash","TrashPage",["system","catalog","tickets","files"]),
  {...page("/settings","settings/settings-layout","SettingsLayout",["settings"]), children:[
    {index:true,element:<Navigate replace to="/settings/profile"/>},
    page("profile","settings/profile","ProfileSettings",["settings","files"]),
    page("security","settings/security","SecuritySettings",["settings"]),
    page("appearance","settings/appearance","AppearanceSettings",["settings"]),
    page("branding","settings/branding","BrandingSettings",["settings"]),
    page("notifications","settings/notifications","NotificationsSettings",["settings"]),
    page("api-keys","settings/api-keys","ApiKeysSettings",["settings"]),
  ]},
];
export const router = createBrowserRouter([
  page("/login","login","LoginPage"),
  page("/forgot-password","auth/forgot-password","ForgotPasswordPage"),
  page("/reset-password","auth/reset-password","ResetPasswordPage"),
  page("/confirm-email","auth/confirm-email","ConfirmEmailPage"),
  page("/tenant-deactivated","tenant-deactivated","TenantDeactivatedPage"),
  page("/impersonation-ended","impersonation-ended","ImpersonationEndedPage"),
  {Component:ProtectedRoute,errorElement:<RouteError/>,children:[{Component:AppShell,children:protectedPages}]},
  page("*","not-found","NotFoundPage"),
]);
