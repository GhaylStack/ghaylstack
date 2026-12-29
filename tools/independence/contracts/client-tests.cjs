"use strict";

// Run with Node and the dependency root of an installed admin checkout.
// All fixtures are parsed in memory. No module declared below may be executed.
const { test } = require("node:test");
const assert = require("node:assert/strict");
const { resolve } = require("node:path");
const ts = require(resolve(process.argv[2] || "clients/admin", "node_modules/typescript"));
const { capture } = require("./clients.cjs");
const { model } = require("./client-ast.cjs");
const { readCalls } = require("./client-calls.cjs");

const admin = "clients/admin/src/routes.tsx";
const dashboard = "clients/dashboard/src/routes.tsx";
const section = "clients/mobile/app/section/[name].tsx";
const access = "clients/mobile/src/access.ts";
const setup = 'import {createBrowserRouter, Navigate} from "react-router-dom";\n';

function fixture() {
  return new Map([
    [admin, setup + [
      'import {Overview, Root, ProtectedRoute, RouteGuard} from "./views";',
      'import {SamplePermissions} from "./policy";',
      'function screen(path, tags, obtain, ...required) {',
      '  return {path, lazy: async () => {',
      '    const Panel = await obtain();',
      '    function Checked() { return <RouteGuard perms={required}><Panel/></RouteGuard> }',
      '    return {Component: Checked};',
      '  }};',
      '}',
      'const cards = [screen("item/:key", ["forms"], () => import("./entry").then(lib=>lib.Card), SamplePermissions.Read)];',
      'const sub = [{index:true, element:<Navigate to="/start" replace/>}, ...cards];',
      'const app = createBrowserRouter([',
      '  {path:"/start", element:<Overview/>},',
      '  {element:<ProtectedRoute/>, children:[{Component:Root, children:sub}]}',
      ']);',
      'fetch("/health/live")'
    ].join("\n")],
    ["clients/admin/src/views.tsx", "export function Overview(){} export function Root(){} export function ProtectedRoute(){} export function RouteGuard(){}"],
    ["clients/admin/src/entry.tsx", 'throw new Error("Fixture cannot run"); export const Card=()=>null;'],
    ["clients/admin/src/policy.ts", 'export const SamplePermissions = {Read:"x"};'],
    [dashboard, setup + [
      'import {navigation} from "./links";',
      'import {ProtectedRoute} from "./security";',
      'const registry = import.meta.glob("./pages/**/*.tsx");',
      'function page(path, file, member, labels=[], link) {',
      '   const Panel = lazy(async () => {',
      '     const content = await registry["./pages/"+file+".tsx"]();',
      '     return { default: content[member] };',
      '   });',
      '   function Check() {',
      '     if(link && !navigation().some(row => row.to === link)) return <Denied/>;',
      '     if(file === "special" && !(can("A") && can("B"))) return <Denied/>;',
      '     return <Panel/>;',
      '   }',
      '   return {path,Component: Check,errorElement:<ErrorView/>};',
      '}',
      'const redirect = (path,to)=>({path,element:<Navigate replace to={to}/>});',
      'const links = [{...page("/catalog", "list", "List", [], "/products"), children:[',
      '  {index:true, element:<Navigate to="new"/>}, page("new/:code?", "special", "Shop")',
      ']}, redirect("/go","/catalog")];',
      'const result = createBrowserRouter([{Component: ProtectedRoute,children:links}]);',
      'fetch("/health/ready");'
    ].join("\n")],
    ["clients/dashboard/src/pages/list.tsx", "export const List=()=>null;"],
    ["clients/dashboard/src/pages/special.tsx", "export function Shop(){}"],
    ["clients/dashboard/src/security.tsx", "export function ProtectedRoute(){}"],
    ["clients/dashboard/src/links.ts", "export const navigation=()=>[];"],
    [section, [
      'import {Inbox} from "../../src/home";',
      'import {requirements} from "../../src/access";',
      'const menu={room:Inbox};',
      'export function Tabs({name}) {',
      ' const Panel=menu[name]; const permission=requirements[name];',
      ' return can(permission) ? <Panel/> : <Missing/>;',
      '}',
      'fetch("/health/live")'
    ].join("\n")],
    [access, 'export const requirements = { room:"Room.Read" } as const;'],
    ["clients/mobile/src/home.tsx","export function Inbox(){}"]
  ]);
}

function changed(file, before, after) {
  const input = fixture();
  const code = input.get(file);
  assert.ok(code.includes(before), "Fixture edit must apply");
  input.set(file, code.replace(before, after));
  return input;
}

test("imported components, nested spreads, user gates, dynamic import records and optional paths", () => {
  const {screens, screenSources, navigationPaths, mobilePermissions} = capture(ts, fixture());
  const card = screens.find(s => s.path === "/item/:key");
  assert.equal(card.protectedRoute, true);
  assert.deepEqual(card.components, ["Card"]);
  assert.deepEqual(card.guards, [["SamplePermissions.Read"]]);
  const page = screens.find(s => s.path === "/catalog/new/:code?");
  assert.deepEqual(page.guards, [["navigation:/products"], ["A", "B"]]);
  assert.deepEqual(page.components, ["Shop"]);
  assert.equal(page.protectedRoute, true);
  assert.equal(screens.find(s => s.path === "/go").redirect, "/catalog");
  assert.ok(navigationPaths.some(s => s.path === "/catalog/new"));
  assert.ok(navigationPaths.some(s => s.path === "/catalog/new/:code"));
  assert.equal(screenSources.find(s => s.path === page.path).source.file, "clients/dashboard/src/pages/special.tsx");
  assert.deepEqual(mobilePermissions, ["Room.Read"]);
  assert.equal(screenSources.find(s => s.app === "mobile").declaredPermission, "Room.Read");
});

test("legacy lazy aliases, JSX guard inheritance and direct mobile checks", () => {
  const input = fixture();
  input.set(admin, setup + [
    'import {ProtectedRoute,RouteGuard} from "./views";',
    'import {SamplePermissions} from "./policy";',
    'const lazyNamed=(load,name)=>lazy(async()=>{const bundle=await load();return {default:bundle[name]}});',
    'const Detail = lazyNamed(()=>import("./entry"),"Card");',
    'const router=createBrowserRouter([{element:<ProtectedRoute/>,children:[',
    ' {path:"library",element:(<RouteGuard perms={[SamplePermissions.Read]}><Detail/></RouteGuard>),',
    '  children:[{index:true,element:<Navigate to="start" replace/>}]}]}]);',
    'fetch("/health/live");'
  ].join("\n"));
  input.set(section, [
    'import {Inbox} from "../../src/home";',
    'export function Show({name}) { const lookup={feed:Inbox}; const Child=lookup[name];',
    'return ui.can("Inbox.Read") ? <Child/> : <Empty/>; }',
    'fetch("/health/ready");'
  ].join("\n"));
  const data = capture(ts, input);
  const index = data.screens.find(x => x.app === "admin" && x.index);
  assert.equal(index.path, "/library");
  assert.deepEqual(index.guards, [["SamplePermissions.Read"]]);
  assert.equal(index.redirect, "start");
  assert.deepEqual(data.mobilePermissions, ["Inbox.Read"]);
});

const invalid = [
  ["dynamic array member", admin, "...cards", "unknown()"],
  ["mutable array", admin, "const sub", "let sub"],
  ["cyclic table", admin, "...cards", "...sub"],
  ["computed path", admin, '"/start", element', 'location.path, element'],
  ["duplicate path", admin, 'path:"/start"', 'path:"/start",path:"/other"'],
  ["overlapping name", admin, "...cards", '...cards, {path:"item/:other",Component:Overview}'],
  ["unbound guard", admin, "perms={required}", "perms={other}"],
  ["unused guard", admin, "Component: Checked", "Component: Panel"],
  ["alternate route factory result", admin, "return {path, lazy", "if (alt) return fallback; return {path, lazy"],
  ["unknown permission", admin, "SamplePermissions.Read)", "policy())"],
  ["unknown page export", admin, "lib.Card", "lib.Absent"],
  ["dynamic import", admin, 'import("./entry")', "import(selected)"],
  ["competing element and Component", admin, "element:<Overview/>", "element:<Overview/>,Component:Root"],
  ["unknown spread", dashboard, '...page("/catalog", "list", "List", [], "/products")', "...config"],
  ["overridden path", dashboard, '"/products"), children', '"/products"), path:"other", children'],
  ["dynamic redirect", dashboard, 'redirect("/go","/catalog")', 'redirect("/go",target)'],
  ["unknown glob", dashboard, 'glob("./pages/**/*.tsx")', 'glob(source)'],
  ["untracked glob target", dashboard, '"special", "Shop"', '"other", "Shop"'],
  ["wrong generated export", dashboard, '"special", "Shop"', '"special", "Missing"'],
  ["missing page guard", dashboard, 'return {path,Component: Check', 'return {path,Component: Panel'],
  ["inverted navigation guard", dashboard, "link && !navigation", "link && navigation"],
  ["inverted page guard", dashboard, '!(can("A")', '(can("A")'],
  ["ambiguous permission mode", dashboard, '&& can("B")', '|| can("B")'],
  ["dynamic mobile dispatch", section, "room:Inbox", "room:choose()"],
  ["duplicate mobile entries", section, "room:Inbox", "room:Inbox,room:Inbox"],
  ["permission mismatch", access, "room:", "other:"],
  ["dynamic permission value", access, '"Room.Read"', 'choose()']
];
for (const [description, file, before, after] of invalid) {
  test("reject " + description, () => {
    const input = changed(file, before, after);
    assert.throws(() => capture(ts, input), {name:"Error"});
  });
}

function calls(text, file = "clients/dashboard/src/api/fixture.ts") {
  return readCalls(model(ts, new Map([[file,text]])));
}

test("local arguments, alias resolution, query elision and stable wildcard segments", () => {
  const result = calls([
    'import { get as load,send as write,id as quote,params as query } from "./http";',
    'const base = "/orders";',
    'const uri = id => base+"/"+quote(id);',
    'const lookup = path => load(path);',
    'lookup(uri(id)+"/lines"+query(filter));',
    'write("PUT", uri(item.id), {token:"payload-secret"});',
    'fetch("/api/v1/orders?nonce=query-secret",{method:"POST",headers:{Auth:"header-secret"}});',
    'const append=flag?"?state=private-query":"";',
    'load("/orders"+append);',
  ].join("\n"));
  assert.deepEqual(result.calls.map(c => [c.method, c.path]), [
    ["GET","/api/v1/orders/{}/lines"], ["PUT","/api/v1/orders/{}"],
    ["POST","/api/v1/orders"], ["GET","/api/v1/orders"]
  ]);
  assert.equal(result.unresolvedCalls.length, 1);
  assert.doesNotMatch(JSON.stringify(result), /secret|private-query|nonce|Auth/);
});

test("dynamic methods, unknown aliases, conditional paths and spread ordering", () => {
  const result = calls([
    'import {apiFetch} from "@/lib/api-client";',
    'apiFetch("/items",{method:"PATCH",...options});',
    'apiFetch("/items",{...options,method:"PATCH"});',
    'apiFetch(dynamic ? "/items" : "/jobs");',
    'apiFetch("/items/"+action);',
    'apiFetch("/items", {method});',
    'fetch(target);',
    'function run(){const apiFetch = unrelated;apiFetch("/api/v1/unrelated");}',
    'const get=map.get;get("/api/v1/unrelated");'
  ].join("\n"));
  assert.equal(result.calls.length, 1);
  assert.equal(result.calls[0].method, "PATCH");
  assert.equal(result.unresolvedCalls.length, 6);
  assert.equal(result.unresolvedCalls.filter(c => c.method === "dynamic").length, 3);
  assert.doesNotMatch(JSON.stringify(result), /unrelated/);
});

test("mobile legacy and current write conventions exclude local storage and empty URLs", () => {
  const result = calls([
    'import {call} from "../native";import {useData} from "../ui";',
    'function older(id){const write=useTicketWrites();write("notes/"+id,"PUT",body)}',
    'function newer(){const write=useWrites();write("POST","/notes",data)}',
    'call("/notes/"+row.id, "DELETE");',
    'useData(allowed ? "/notes?private=omitted" : "");',
    'this.vault.write(record);'
  ].join("\n"),"clients/mobile/src/features/notes.tsx");
  assert.deepEqual(result.calls.map(c => [c.method,c.path]), [
    ["PUT","/api/v1/notes/{}"],["POST","/api/v1/notes"],
    ["DELETE","/api/v1/notes/{}"],["GET","/api/v1/notes"]
  ]);
  assert.equal(result.excludedCalls.length, 1);
  assert.deepEqual(result.unresolvedCalls, []);
});

test("rendered section permission references are recorded even if presentation names change", () => {
  const input = fixture();
  input.set(section,input.get(section).replaceAll("Panel","Renamed").replaceAll("menu","destinations"));
  assert.equal(capture(ts, input).screens.at(-1).path, "/section/room");
});

test("a reusable resource prefix and named importer preserve two operation identities", () => {
  const files = new Map([
    ["clients/dashboard/src/api/loans.ts", [
      'import {send as publish, id as encode} from "./http";',
      'const patron = key => "/patrons/" + encode(key);',
      'export function cancel(patronId,loanId) {',
      '  return publish("DELETE",patron(patronId)+"/loans/"+encode(loanId));',
      '}',
      'export function renew(patronId) {',
      '  return publish("POST",patron(patronId)+"/loans/renew",{});',
      '}'
    ].join("\n")],
    ["clients/dashboard/src/api/desk.ts", [
      'import {cancel,renew as extend} from "./loans";',
      'export function release(owner,id){return cancel(owner,id)}',
      'export function checkout(owner){return extend(owner)}'
    ].join("\n")]
  ]);
  const result = readCalls(model(ts, files));
  assert.equal(result.calls.length, 2);
  assert.equal(result.unresolvedCalls.length, 0);
  assert.deepEqual(result.delegatedCalls.map(a => [a.helper,a.member,a.method,a.path]), [
    ["cancel","cancel","DELETE","/api/v1/patrons/{}/loans/{}"],
    ["extend","renew","POST","/api/v1/patrons/{}/loans/renew"]
  ]);
});

test("forwarded mobile GET elides query values and never counts a second transport", () => {
  const files = new Map([
    ["clients/mobile/src/native.ts", [
      'export async function view(id:string) {',
      '  const result = await call<string>("/albums/"+id+"/cover?size=small");',
      '  return result;',
      '}'
    ].join("\n")],
    ["clients/mobile/src/features/list.tsx", [
      'import {view as cover,call as invoke} from "../native";',
      'export function items(){ return <Preview select={x=>cover(x.id)}/> }',
      'invoke("/albums")'
    ].join("\n")]
  ]);
  const result = readCalls(model(ts, files));
  assert.deepEqual(result.calls.map(c => c.path), ["/api/v1/albums/{}/cover","/api/v1/albums"]);
  assert.equal(result.delegatedCalls.length, 1);
  const link = result.delegatedCalls[0];
  assert.equal(link.method, "GET");
  assert.equal(link.target, "clients/mobile/src/native.ts");
  assert.equal(link.path, "/api/v1/albums/{}/cover");
  assert.doesNotMatch(JSON.stringify(result), /small/);
});

test("do not infer a transport from ambiguous helpers, shadowing or a similarly named export", () => {
  const files = new Map([
    ["clients/admin/src/transport.ts", [
      'export function branch(flag){ if(flag) return fetch("/api/v1/x"); return fetch("/api/v1/y") }',
      'export function missing(url){ fetch("/api/v1/a"); return fetch(url) }',
      'export function item(){return fetch("/api/v1/item")}',
      'export function unrelated(){return () => fetch("/api/v1/b")}'
    ].join("\n")],
    ["clients/admin/src/consumers.ts", [
      'import {branch,missing,item,unrelated} from "./transport";',
      'import {item as other} from "./other";',
      'function child(item){ item() }',
      'branch(true); missing(uri); unrelated(); other();'
    ].join("\n")],
    ["clients/admin/src/other.ts", 'export function item(){ return 0 }']
  ]);
  const result = readCalls(model(ts, files));
  assert.equal(result.unresolvedCalls.length, 1);
  assert.deepEqual(result.delegatedCalls, []);
});
