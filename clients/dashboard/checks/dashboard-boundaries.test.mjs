import {after,beforeEach,test} from "node:test";
import assert from "node:assert/strict";
import {fileURLToPath} from "node:url";
import {createServer} from "vite";

// Run with node --test. Vite translates the actual dashboard modules in memory.
// This harness opens no ports and never provides a real browser store or network.
const server = await createServer({
  root:fileURLToPath(new URL("../",import.meta.url)),
  configFile:false,envFile:false,logLevel:"silent",publicDir:false,
  server:{middlewareMode:true,hmr:false,watch:null},
  optimizeDeps:{noDiscovery:true,include:[]},
  resolve:{alias:{"@":fileURLToPath(new URL("../src",import.meta.url))}},
});
after(()=>server.close());
const load = path=>server.ssrLoadModule("/src/"+path+".ts");
const originals = new Map();
function replace(name,value) {
  if(!originals.has(name)) originals.set(name,Object.getOwnPropertyDescriptor(globalThis,name));
  Object.defineProperty(globalThis,name,{value,writable:true,configurable:true});
}
after(()=>{
  for(const [name,original] of originals) {
    if(original) Object.defineProperty(globalThis,name,original);
    else Reflect.deleteProperty(globalThis,name);
  }
});
function storage() {
  const items = new Map();
  return {
    getItem:key=>items.get(key)??null,setItem:(key,value)=>items.set(key,String(value)),
    removeItem:key=>items.delete(key),clear:()=>items.clear(),
  };
}
replace("navigator",{language:"en-US"});
replace("localStorage",storage());
replace("sessionStorage",storage());
replace("location",new URL("https://dashboard.invalid/login"));
const unexpected = ()=>{throw new Error("Unexpected request");};
replace("fetch",unexpected);

const jwt = await load("auth/jwt");
const state = await load("auth/token-store");
const {tokenStore,sessionScope,sessionSignal,establishSession} = state;
const client = await load("lib/api-client");
const i18n = await load("i18n");
const regional = await load("lib/regional");
const identity = await load("api/identity");
const activity = await load("auth/inactivity");
const {params,id} = await load("api/http");
const now = Date.parse("2026-03-11T00:00:00Z");
const encoded = fields=>"head."+Buffer.from(JSON.stringify(fields)).toString("base64url")+".tail";
const first = encoded({tenant:"unit",sub:"one",name:"أحمد · Zoë"});
const rotated = encoded({tenant:"unit",sub:"one",exp:Math.ceil(Date.now()/1000)+600});
function signIn() {establishSession(first,"r1","unit");}
beforeEach(()=>{
  replace("fetch",unexpected);
  tokenStore.clear();localStorage.clear();sessionStorage.clear();
  regional.configureRegional();
});

test("JWT display claims preserve UTF-8 and malformed payloads fail closed",()=>{
  assert.equal(jwt.decodeJwt(first).name,"أحمد · Zoë");
  for(const value of ["","one.two","one....tail","one.%.tail",encoded([]),encoded({sub:{}})])
    assert.equal(jwt.decodeJwt(value),null);
  assert.equal(jwt.isTokenExpired({}),false);
  assert.equal(jwt.isTokenExpired({exp:Date.now()/1000+5}),true);
  assert.equal(jwt.isTokenExpired(jwt.decodeJwt(rotated)),false);
});

test("same-subject rotation retains grants, actor or tenant changes invalidate the session",()=>{
  signIn();
  const signal = sessionSignal();
  const original = sessionScope();
  tokenStore.setPermissions(["Permissions.Users.View"]);
  tokenStore.setTokens(rotated,"r2");
  assert.equal(sessionScope(),original);assert.equal(signal.aborted,false);
  assert.deepEqual(tokenStore.getPermissions(),["Permissions.Users.View"]);
  const acting = encoded({sub:"one",tenant:"unit",act_sub:"actor",act_tenant:"unit"});
  tokenStore.beginImpersonation(acting,"unit");
  assert.equal(signal.aborted,true);assert.notEqual(sessionScope(),original);
  assert.equal(tokenStore.getRefreshToken(),null);assert.deepEqual(tokenStore.getPermissions(),[]);
  assert.equal(tokenStore.restoreStashedActor(),true);
  assert.equal(tokenStore.getAccessToken(),rotated);assert.equal(tokenStore.getRefreshToken(),"r2");
  const previous = sessionSignal();
  tokenStore.setTenant("other");assert.equal(previous.aborted,true);
  tokenStore.clear();assert.equal(tokenStore.getTenant(),"other");
  assert.equal(tokenStore.hasImpersonationStash(),false);
});

test("malformed grants and storage restrictions do not grant access",async()=>{
  localStorage.setItem("GhaylStack.dashboard.permissions",'["Permissions.Admin",2]');
  localStorage.setItem("GhaylStack.admin.accessToken","outside");
  assert.deepEqual(tokenStore.getPermissions(),[]);
  assert.equal(tokenStore.getAccessToken(),null);
  const storage = localStorage;
  replace("localStorage",{getItem:unexpected,setItem:unexpected,removeItem:unexpected});
  try {
    assert.deepEqual(tokenStore.getPermissions(),[]);
    assert.equal(tokenStore.getAccessToken(),null);
    assert.throws(signIn,/storage unavailable/);
  } finally { replace("localStorage",storage); }
});

test("idle boundary, warning rounding and one-time expiry notice",()=>{
  const evaluate = elapsed=>activity.evaluateInactivity(now+elapsed,now,60000,4500);
  assert.equal(evaluate(59999).phase,"active");
  assert.deepEqual(evaluate(60000),{phase:"warning",secondsLeft:5});
  assert.deepEqual(evaluate(64499),{phase:"warning",secondsLeft:1});
  assert.deepEqual(evaluate(64500),{phase:"expired",secondsLeft:0});
  activity.markSignedOut("inactivity");
  assert.equal(activity.consumeSignedOutReason(),"inactivity");
  assert.equal(activity.consumeSignedOutReason(),null);
});

test("locale tag grammar rejects empty, invalid and unsupported subtags",()=>{
  for(const tag of ["ar","ar-eg","AR-om-x-1","ar-12345678"]) assert.equal(i18n.supportedLanguage(tag),"ar-OM");
  for(const tag of ["en","EN-GB","en-001"]) assert.equal(i18n.supportedLanguage(tag),"en-US");
  for(const tag of ["","ar-","ar--OM","ar-123456789","EN-US ","en_US","pt-BR","ar-ع"]) assert.equal(i18n.supportedLanguage(tag),undefined);
});

test("regional precision, local midnight, currency eligibility and phone digits",()=>{
  assert.equal(regional.regionalMoney(12,"OMR","ar-OM"),"OMR 12.000");
  assert.equal(regional.currencyStep("OMR"),"0.001");assert.equal(regional.currencyStep("USD"),"0.01");
  assert.equal(regional.commonCurrency([]),"OMR");assert.equal(regional.commonCurrency(["OMR","USD"]),null);
  const midnight=new Date("2026-03-10T20:00:00Z");
  assert.equal(regional.regionalDate(midnight,"ar"),"11/03/2026");
  assert.equal(regional.regionalHour(midnight),0);
  assert.equal(regional.regionalDayKey(midnight),"2026-03-11");
  assert.equal(regional.normalizePhone("۹۱٢٣ ٤٥٦۷"),"+96891234567");
  assert.equal(regional.normalizePhone("00 968 (9123) 45.67"),"+96891234567");
  assert.equal(regional.normalizePhone("+968"),undefined);
  assert.equal(regional.validPhone("+9681234567"),false);
  assert.equal(regional.validPhone("+14155550123"),true);
  regional.configureRegional({defaultCurrency:"bad",timeZone:"bad",callingCode:"wrong",walletCurrencyAware:false});
  assert.equal(regional.defaultCurrency(),"OMR");
  assert.equal(regional.regionalHour(midnight),0);
  assert.equal(regional.canRequestTopup("OMR",true),false);
  assert.equal(regional.canRequestTopup("USD",false),true);
});

test("permission-aware navigation keeps delegated work accessible",async()=>{
  const {navigation} = await load("components/layout/nav-data");
  const links=grants=>navigation(grants).map(entry=>entry.to);
  assert.deepEqual(links([]).sort(),["/","/activity","/settings","/system/health","/workflows/delegations","/workflows/tasks"]);
  const limited = links(["Permissions.Catalog.Products.Restore","Permissions.Billing.View","Permissions.Chat.Channels.View"]);
  for(const key of ["/system/trash","/subscription","/wallet","/invoices","/chat"]) assert.ok(limited.includes(key));
  for(const key of ["/catalog/products","/files","/reports","/identity/users","/organizations"]) assert.ok(!limited.includes(key));
});

test("a single shared refresh rotates and replays protected calls once",async()=>{
  signIn();
  let rotations=0,reads=0;
  replace("fetch",async(url,{headers,body})=>{
    assert.equal(headers.has("x-ghayl-app"),false);
    assert.equal(headers.get("tenant"),"unit");
    assert.equal(headers.get("Accept-Language"),"en-US");
    if(url.endsWith("/token/refresh")) {
      rotations++;
      assert.deepEqual(JSON.parse(body),{token:first,refreshToken:"r1"});
      assert.equal(headers.has("Authorization"),false);
      return Response.json({token:rotated,refreshToken:"r2"});
    }
    reads++;
    if(headers.get("Authorization")==="Bearer "+first) return Response.json({}, {status:401});
    assert.equal(headers.get("Authorization"),"Bearer "+rotated);
    return Response.json({ok:true});
  });
  const values = await Promise.all([client.apiFetch("/one"),client.apiFetch("/two")]);
  assert.deepEqual(values,[{ok:true},{ok:true}]);assert.equal(reads,4);assert.equal(rotations,1);
  assert.equal(tokenStore.getRefreshToken(),"r2");
});

test("a changed pair cancels a stale refresh without clearing its successor",async()=>{
  signIn();
  let deliver;
  replace("fetch",()=>new Promise(resolve=>{deliver=resolve;}));
  const firstRotation = client.refreshAccessToken();
  assert.equal(client.refreshAccessToken(),firstRotation);
  tokenStore.setTokens(rotated,"r2");
  deliver(Response.json({token:first,refreshToken:"obsolete"}));
  await assert.rejects(firstRotation,{name:"AbortError"});
  assert.equal(tokenStore.getRefreshToken(),"r2");
  assert.equal(tokenStore.getAccessToken(),rotated);
});

test("switching actor during a protected request prevents stale data and replay",async()=>{
  signIn();
  let release,calls=0;
  replace("fetch",()=>new Promise(resolve=>{calls++;release=resolve;}));
  const previous = client.apiFetch("/delayed");
  const actor = encoded({tenant:"unit",sub:"one",act_sub:"different",act_tenant:"unit"});
  tokenStore.beginImpersonation(actor,"unit");
  release(Response.json({error:"expired"},{status:401}));
  await assert.rejects(previous,{name:"AbortError"});
  assert.equal(calls,1);
  assert.equal(tokenStore.getAccessToken(),actor);
});

test("already canceled requests never start transport, deadlines abort without ending session",async()=>{
  signIn();
  let count=0;
  replace("fetch",(_,{signal})=>new Promise((_,reject)=>{
    count++;
    signal.addEventListener("abort",()=>reject(signal.reason),{once:true});
  }));
  const controller = new AbortController();
  controller.abort();
  await assert.rejects(client.apiFetch("/abort",{signal:controller.signal}),{name:"AbortError"});
  assert.equal(count,0);
  await assert.rejects(client.apiFetch("/deadline",{timeoutMs:8}),{name:"TimeoutError"});
  assert.equal(count,1);assert.equal(tokenStore.getAccessToken(),first);
});

test("anonymous challenge carries explicit dashboard tenant and never replays",async()=>{
  const auth = await load("auth/api");
  signIn();
  let count=0;
  replace("fetch",async(url,{headers,body,method})=>{
    count++;
    assert.equal(url,"/api/v1/identity/token/issue");assert.equal(method,"POST");
    assert.equal(headers.get("x-ghayl-app"),"dashboard");assert.equal(headers.get("tenant"),"chosen");
    assert.deepEqual([...headers.keys()].filter(key=>key.startsWith("x-")),["x-ghayl-app"]);
    assert.equal(headers.has("Authorization"),false);
    assert.deepEqual(Object.keys(JSON.parse(body)).sort(),["email","password"]);
    return Response.json({code:"Identity.TwoFactorRequired"},{status:401});
  });
  await assert.rejects(auth.issueToken({email:"test@example.invalid",password:"",tenant:"chosen"}),auth.isTwoFactorRequiredError);
  assert.equal(count,1);assert.equal(tokenStore.getAccessToken(),first);
});

test("ordinary 403 stays local, tenant deactivation and actor expiry issue distinct events",async()=>{
  signIn();
  const events=[];
  replace("window",new EventTarget());
  window.addEventListener("dashboard:access-denied",event=>events.push(event.detail));
  replace("fetch",async()=>Response.json({reason:"denied"},{status:403}));
  await assert.rejects(client.apiFetch("/ordinary"),{status:403});
  assert.equal(events.length,0);
  replace("fetch",async()=>Response.json({code:"Multitenancy.TenantDeactivated"},{status:403}));
  await assert.rejects(client.apiFetch("/tenant"),client.isTenantDeactivatedError);
  assert.equal(events.length,1);assert.equal(client.isTenantDeactivatedError(events[0]),true);
  tokenStore.beginImpersonation(encoded({sub:"person",act_sub:"one",tenant:"unit"}),"unit");
  replace("fetch",async()=>Response.json({reason:"ended"},{status:401}));
  await assert.rejects(client.apiFetch("/actor"),client.isImpersonationRevokedError);
  assert.equal(events.length,2);assert.equal(events[1].problem.reason,"ended");
});

test("wire helpers encode identifiers and preserve false and zero values",()=>{
  assert.equal(id("A/B"),"A%2FB");assert.throws(()=>id(".."),TypeError);
  assert.equal(params({flag:false,count:0,q:null,search:"two words"},true),"?Flag=false&Count=0&Search=two+words");
  assert.equal(client.explainProblem(400,{errors:{a:["one"],b:["two"]}}),"one\ntwo");
  assert.equal(client.explainProblem(403,{title:"fallback",detail:"detail",reason:"reason"}),"403 · reason");
});

test("a profile 412 preserves the ETag contract and has no automatic write retry",async()=>{
  signIn();
  let writes=0;
  replace("fetch",async(url,{method,headers,body})=>{
    assert.equal(url,"/api/v1/identity/profile");
    if(method!=="PUT") return Response.json({id:"one"},{headers:{ETag:'W/"v2"'}});
    writes++;
    assert.equal(headers.get("If-Match"),'"v2"');
    assert.deepEqual(JSON.parse(body),{id:"one",firstName:null,lastName:"ح",phoneNumber:"00 968",locale:"en-US",deleteCurrentImage:false});
    return Response.json({title:"conflict"},{status:412});
  });
  const {profile,etag}=await identity.getMyProfileWithETag();
  await assert.rejects(identity.updateMyProfile({profile,expectedETag:etag,firstName:null,lastName:"ح",phoneNumber:"00 968",locale:"en-US"}),{status:412});
  assert.equal(writes,1);
});

test("report exports omit paging, retain filters and deliver response bytes",async()=>{
  const report = await load("api/reports");
  signIn();
  const applied={from:"2026-03-01",priority:"High",page:2,pageSize:25};
  replace("fetch",async(url,{method,body})=>{
    assert.equal(method,"POST");assert.equal(url,"/api/v1/reports/r/export/csv");
    assert.deepEqual(JSON.parse(body),{from:applied.from,priority:applied.priority});
    return new Response(new Uint8Array([65,66]));
  });
  const bytes=await report.exportReport({id:"r",format:"csv",parameters:applied});
  assert.equal(await bytes.text(),"AB");assert.equal(applied.page,2);
});

test("a conflict merges untouched profile fields without replacing edits",async()=>{
  const {fields,preserveEdits} = await load("pages/settings/profile-draft");
  const before=fields({profile:{firstName:"A",lastName:"B",phoneNumber:"old"}});
  const local={...before,firstName:"edited",lastName:""};
  const updated=preserveEdits(before,local,{profile:{firstName:"new",lastName:"another",phoneNumber:"remote"}});
  assert.deepEqual(updated,{firstName:"edited",lastName:"",phone:"remote"});
});

test("brand assets use explicit origins, bounded inputs and safe legacy paths",async()=>{
  const {safeBrandAsset,isPaletteColor} = await load("lib/branding-assets");
  const {env} = await load("env");
  const old=env.brandingAssetOrigins;
  env.brandingAssetOrigins=["https://static.invalid"];
  try {
    const legacy="uploads/tenanttheme/"+"b".repeat(32)+"_acme.png";
    assert.equal(safeBrandAsset(legacy),location.origin+"/"+legacy);
    assert.equal(safeBrandAsset("/brand/logo.png"),location.origin+"/brand/logo.png");
    assert.equal(safeBrandAsset("https://static.invalid/icon.png"),"https://static.invalid/icon.png");
    for(const path of ["/uploads/tenanttheme/short_logo.png","//static.invalid/file",
      "https://other.invalid/icon.png","https://name@static.invalid/a.png","http://static.invalid/a.png",
      "/separated name.png","/../path","/%2e%2e/wrong","/a\\b","data:image/png,123","/"+"a".repeat(2050)])
      assert.equal(safeBrandAsset(path),undefined);
    for(const color of ["#AABBCC","#aAbbCC80"])assert.equal(isPaletteColor(color),true);
    for(const color of ["#abc","ABCDEF","#123456;","var(--example)"])assert.equal(isPaletteColor(color),false);
  } finally {env.brandingAssetOrigins=old;}
});

test("custom accents wrap hue, clamp chroma and provide all brand stops",async()=>{
  const {clampAccent,buildCustomBrandStops} = await load("components/theme/appearance-options");
  assert.deepEqual(clampAccent({h:-1,c:3}),{h:359,c:1.4});
  assert.deepEqual(clampAccent({h:720,c:-1}),{h:0,c:0.4});
  assert.deepEqual(clampAccent(null),{h:12,c:1});
  const stops = buildCustomBrandStops({h:12,c:1});
  assert.equal(stops.length,11);
  assert.equal(stops[0].var,"--color-brand-50");
  assert.equal(stops.at(-1).var,"--color-brand-950");
});

test("SSE accepts bytewise UTF-8, CRLF, comments, JSON and multiline text",async()=>{
  const {eventDecoder} = await load("sse/decode");
  const events=[];
  const feed=eventDecoder(event=>events.push(event));
  const payload=': hello\r\nid: 7\r\nevent: حالة\r\ndata: {"message":"جديد"}\r\n\r\ndata: line one\ndata: line two\n\n';
  for(const byte of new TextEncoder().encode(payload)) feed(Uint8Array.of(byte));
  feed();
  assert.equal(events.length,2);
  assert.deepEqual(events[0].data,{message:"جديد"});
  assert.equal(events[0].type,"حالة");assert.equal(events[0].id,"7");
  assert.equal(events[1].data,"line one\nline two");assert.equal(events[1].type,"message");
});

test("channel windows deduplicate overlap, reject foreign rows and preserve chronology",async()=>{
  const {orderMessages,canMerge,groupReactions,mentionAt} = await load("pages/chat/chat-utils");
  const first={channelId:"a",id:"first",authorUserId:"one",createdAtUtc:new Date(now).toISOString()};
  const second={...first,id:"second",createdAtUtc:new Date(now+5000).toISOString()};
  const rows=orderMessages([[second,{...first,body:"updated"}],[{...first,body:"stale"},{...second,id:"foreign",channelId:"b"}]],"a");
  assert.deepEqual(rows.map(row=>row.id),["first","second"]);
  assert.equal(rows[0].body,"updated");assert.equal(canMerge(first,second),true);
  assert.equal(canMerge(first,{...second,authorUserId:"another"}),false);
  assert.equal(canMerge(first,{...second,deletedAtUtc:"later"}),false);
  assert.deepEqual(groupReactions({reactions:[{emoji:"👀",userId:"one"},{emoji:"👀",userId:"two"}]},"two"),[{emoji:"👀",mine:true,count:2}]);
  assert.equal(mentionAt("id@address",10),null);
  assert.equal(mentionAt("@a",2),null);
  assert.equal(mentionAt("hi @علي",7).term,"علي");
});

test("chat requests use a stable caller key, scoped routes and encoded reactions",async()=>{
  signIn();
  const chat=await load("api/chat");
  const calls=[];
  replace("fetch",async(url,init)=>{
    calls.push({url,...init});
    return Response.json([]);
  });
  assert.deepEqual(await chat.getPresence([]),[]);
  assert.equal(calls.length,0);
  await chat.listMyChannels({page:3,pageSize:1000});
  await chat.sendMessage({channelId:"a",body:"test",idempotencyKey:"attempt-1"});
  await chat.removeReaction("m","👍");
  assert.equal(calls[0].url,"/api/v1/chat/channels?page=3&pageSize=100");
  assert.equal(calls[1].url,"/api/v1/chat/channels/a/messages");
  assert.equal(calls[1].headers.get("Idempotency-Key"),"attempt-1");
  assert.deepEqual(JSON.parse(calls[1].body),{body:"test",attachments:[],parentMessageId:null});
  assert.equal(calls[2].url,"/api/v1/chat/messages/m/reactions/"+encodeURIComponent("👍"));
});

test("organization assignment boundaries and subtree exclusions",async()=>{
  const {period,closed}=await load("pages/organizations/period");
  const {flatUnits,excludedSubtree}=await load("pages/organizations/hooks");
  const iso=offset=>new Date(now+offset).toISOString();
  const base={validFromUtc:iso(-10),validUntilUtc:null};
  assert.equal(period(base,now),"current");
  assert.equal(period({...base,validFromUtc:iso(1)},now),"scheduled");
  assert.equal(period({...base,validUntilUtc:iso(7*86400000)},now),"expiring");
  assert.equal(period({...base,validUntilUtc:iso(0)},now),"expired");
  assert.equal(period({...base,endedOnUtc:iso(-1)},now),"ended");
  assert.equal(period({...base,revokedOnUtc:iso(-2)},now),"revoked");
  assert.equal(closed("expiring"),false);assert.equal(closed("revoked"),true);
  const nodes=flatUnits([{id:"one",children:[{id:"two",parentId:"one"}]},{id:"three",parentId:"two"},{id:"four"}]);
  assert.deepEqual([...excludedSubtree(nodes,"one")],["one","two","three"]);
});

test("ticket assignment names differ from creation and filtering",async()=>{
  signIn();
  const ticket=await load("api/tickets");
  const calls=[];
  replace("fetch",async(url,init)=>{calls.push({url,...init});return Response.json({});});
  await ticket.searchTickets({overdueOnly:false,assignedToUserId:"u"});
  await ticket.createTicket({title:"test",assignedToUserId:"u"});
  await ticket.assignTicket("id",null);
  assert.equal(calls[0].url,"/api/v1/tickets?pageNumber=1&pageSize=20&assignedToUserId=u");
  assert.deepEqual(JSON.parse(calls[1].body),{priority:"Medium",description:null,assignedToUserId:"u",title:"test"});
  assert.equal(calls[2].url,"/api/v1/tickets/id/assign");
  assert.deepEqual(JSON.parse(calls[2].body),{assigneeUserId:null});
});

test("handoff always scrubs the fragment, even without a token, and drops stale grants",async()=>{
  const {installImpersonationFromHash} = await load("auth/impersonation-handoff");
  const changes=[];
  replace("history",{state:{},replaceState:(_state,_title,path)=>changes.push(path)});
  signIn();
  tokenStore.setPermissions(["Permissions.Billing.View"]);
  replace("location",new URL("https://dashboard.invalid/chat?x=1#impersonate?tenant=unit"));
  await installImpersonationFromHash();
  assert.deepEqual(changes,["/chat?x=1"]);assert.equal(tokenStore.getAccessToken(),first);
  const target = encoded({sub:"next",tenant:"unit",act_sub:"one"});
  location.hash="#impersonate?tenant=unit&locale=xx&token="+target;
  await installImpersonationFromHash();
  assert.deepEqual(changes,["/chat?x=1","/chat?x=1"]);
  assert.equal(tokenStore.getAccessToken(),target);assert.equal(tokenStore.getRefreshToken(),null);
  assert.deepEqual(tokenStore.getPermissions(),[]);assert.equal(tokenStore.hasImpersonationStash(),true);
  tokenStore.clear();assert.equal(tokenStore.hasImpersonationStash(),false);
});

test("readiness is anonymous and preserves logical and HTTP status",async()=>{
  signIn();
  const health=await load("api/health");
  replace("fetch",async(url,{headers})=>{
    assert.equal(url,"/health/ready");
    assert.equal(new Headers(headers).get("authorization"),null);
    assert.equal(new Headers(headers).get("Accept-Language"),"en-US");
    return Response.json({status:"Degraded",results:[]},{status:503});
  });
  const data=await health.getReadiness();
  assert.equal(data.status,"Degraded");assert.equal(data.httpStatus,503);
  assert.ok(data.roundTripMs>=0 && Number.isFinite(Date.parse(data.fetchedAt)));
  replace("fetch",async()=>new Response("",{status:404}));
  await assert.rejects(health.getReadiness(),{status:404});
});

test("namespace loading is demand-driven in both languages",async()=>{
  replace("document",{documentElement:{}});
  replace("location",new URL("https://dashboard.invalid/login?culture=ar"));
  await i18n.initI18n("en-US");
  assert.equal(i18n.activeLanguage(),"ar-OM");assert.equal(document.documentElement.dir,"rtl");
  const instance=i18n.default;
  for(const required of ["auth","notifications","common"]) assert.equal(instance.hasResourceBundle("ar-OM",required),true);
  for(const language of ["ar-OM","en-US"]) assert.equal(instance.hasResourceBundle(language,"chat"),false);
  await i18n.loadNamespaces(["chat","files"]);
  for(const language of ["ar-OM","en-US"]) assert.equal(instance.hasResourceBundle(language,"chat"),true);
  assert.equal(await i18n.changeLanguage("pt-BR"),false);
  assert.equal(i18n.activeLanguage(),"ar-OM");
  const signal = AbortSignal.abort();
  assert.equal(await i18n.changeLanguage("en",signal),false);
  assert.equal(i18n.activeLanguage(),"ar-OM");
  assert.equal(await i18n.changeLanguage("en-GB"),true);assert.equal(document.documentElement.dir,"ltr");
  await Promise.all([i18n.changeLanguage("ar"),i18n.loadNamespaces(["organizations","workflows","tickets"])]);
  assert.equal(i18n.activeLanguage(),"ar-OM");
  for(const ns of ["organizations","workflows","tickets"])assert.equal(instance.hasResourceBundle("ar-OM",ns),true);
  await i18n.changeLanguage("en");

});

test("upload validation rejects a missing extension, wrong type or oversized input before transport",async()=>{
  const {validateFile,UploadError,formatBytes} = await load("hooks/use-file-upload");
  const options={category:"Image",allowedExtensions:["png",".jpg"],maxBytes:1024};
  assert.doesNotThrow(()=>validateFile({name:"image.JPG",size:1024},options));
  for(const [name,size,expected] of [
    ["none",18,"upload.noExtension"],["image.svg",16,"upload.extensionNotAllowed"],["image.png",1025,"upload.tooLarge"],
  ]) assert.throws(()=>validateFile({name,size},options),error=>error instanceof UploadError && error.messageKey===expected);
  assert.equal(formatBytes(1536),"1.5 KB");assert.equal(formatBytes(1024**3),"1.00 GB");
});

test("workflow decisions keep the viewed revision and org mutations use nested assignment routes",async()=>{
  const {writeWorkflow}=await load("api/workflows");
  const {writeOrganization}=await load("api/organizations");
  signIn();
  const calls=[];
  replace("fetch",async(url,options)=>{calls.push({url,...options});return Response.json("ok");});
  const decision={id:"request",expectedRevision:13,action:"Return",comment:"تعديل"};
  await writeWorkflow({path:"requests/act",body:decision});
  await writeOrganization({path:"units/branch/grants/g1/revoke"});
  assert.equal(calls[0].url,"/api/v1/workflows/requests/act");
  assert.deepEqual(JSON.parse(calls[0].body),decision);
  assert.equal(calls[1].url,"/api/v1/organizations/units/branch/grants/g1/revoke");assert.equal(calls[1].method,"POST");
});

test("the locale writer merges a fresh profile, retries a conflict once and keeps a failed optional rotation local",async()=>{
  const locale=await load("auth/locale");
  signIn();
  let reads=0,writes=0,rotations=0;
  const done=Promise.withResolvers ? Promise.withResolvers() : null;
  replace("fetch",async(url,{method,headers,body})=>{
    if(url.endsWith("/token/refresh")){
      rotations++;done?.resolve();
      return Response.json({},{status:401});
    }
    assert.equal(url,"/api/v1/identity/profile");
    if(method==="PUT") {
      writes++;
      assert.equal(headers.get("If-Match"),'"r'+reads+'"');
      assert.deepEqual(JSON.parse(body),{id:"one",firstName:null,lastName:"v"+reads,phoneNumber:"00 968",locale:"ar-OM",deleteCurrentImage:false});
      return writes===1?Response.json({},{status:412}):new Response(null,{status:204});
    }
    reads++;
    return Response.json({id:"one",firstName:null,lastName:"v"+reads,phoneNumber:"00 968",locale:"en-US"},{headers:{ETag:'W/"r'+reads+'"'}});
  });
  await locale.chooseLanguage("ar-OM");
  if(done)await Promise.race([done.promise,new Promise(resolve=>setTimeout(resolve,1000))]);
  else await new Promise(resolve=>setTimeout(resolve,500));
  await new Promise(resolve=>setImmediate(resolve));
  assert.deepEqual([reads,writes,rotations],[2,2,1]);assert.equal(tokenStore.getAccessToken(),first);
  assert.equal(i18n.activeLanguage(),"ar-OM");
  await i18n.changeLanguage("en-US");
});

test("tenant handoff ignores profile override and locale writes while impersonating",async()=>{
  const locale=await load("auth/locale");
  tokenStore.beginImpersonation(encoded({sub:"two",tenant:"unit",act_sub:"one",act_tenant:"unit"}),"unit");
  let calls=0;
  replace("fetch",async()=>{calls++;return Response.json({});});
  await locale.loadProfileLanguage();
  await locale.chooseLanguage("ar-OM");
  await new Promise(resolve=>setTimeout(resolve,300));
  assert.equal(i18n.activeLanguage(),"ar-OM");
  assert.equal(calls,0);
});

test("user search trims text and role creation preserves the empty string identifier",async()=>{
  signIn();
  const calls=[];
  replace("fetch",async(url,init)=>{calls.push({url,...init});return Response.json({});});
  await identity.searchUsers({search:"  تجربة  ",isActive:false});
  await identity.upsertRole({id:"",name:"Editors"});
  assert.equal(calls[0].url,"/api/v1/identity/users/search?PageNumber=1&PageSize=20&Search="+encodeURIComponent("تجربة")+"&IsActive=false");
  assert.equal(calls[1].url,"/api/v1/identity/roles");
  assert.equal(calls[1].method,"POST");
  assert.deepEqual(JSON.parse(calls[1].body),{id:"",name:"Editors"});
});

test("failed explicit impersonation end retains the saved actor for rollback",async()=>{
  signIn();
  tokenStore.beginImpersonation(encoded({sub:"two",act_sub:"one",tenant:"unit"}),"unit");
  replace("fetch",async()=>Response.json({reason:"already ended"},{status:401}));
  let redirects=0;
  replace("window",new EventTarget());
  window.addEventListener("dashboard:access-denied",()=>redirects++);
  await assert.rejects(identity.endImpersonation(),{status:401});
  assert.equal(redirects,0);
  assert.equal(tokenStore.restoreStashedActor(),true);
  assert.equal(tokenStore.getAccessToken(),first);
  assert.equal(tokenStore.getRefreshToken(),"r1");
});
