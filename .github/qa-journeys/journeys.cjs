// The seed password arrives on stdin. Screenshots are made only on authenticated,
// read-only views, after this file's text and sensitive-field checks.
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const [app, out] = process.argv.slice(2);
const { chromium } = require(path.join(app, 'clients/admin/node_modules/playwright'));
const password = fs.readFileSync(0, 'utf8');
const result = { source: process.env.CANDIDATE_SHA, steps: [], frames: [] };
const save = () => fs.writeFileSync(path.join(out, 'browser.json'), JSON.stringify(result, null, 2));
const local = url => ['localhost', '127.0.0.1', '[::1]'].includes(new URL(url).hostname);
const btn = (page, name) => page.getByRole('button', {name, exact: typeof name === 'string'}).first();
const visible = loc => loc.first().waitFor({state:'visible'});
const ok = (condition, code) => { if (!condition) throw Object.assign(new Error(), {codeSafe:code}); };
const api = 'https://localhost:7030/api/v1/';
let stage, browser, root, tenant, unit, invoice, definition, requestId, ticketId;
const title = 'Service desk rehearsal', flow = 'Service desk review', subject = 'Review service request', category = 'Service desk';
const requestRoute = (r, suffix) => new URL(r.url()).pathname.replace(/\/$/, '').endsWith(suffix);
async function step(name, action) {
  stage = {name, http:[]}; result.steps.push(stage); save();
  try { await action(); stage.status = 'pass'; }
  catch (e) { stage.status = 'hold'; stage.reason = e.codeSafe || (e.name === 'TimeoutError' ? 'element-or-response-timeout' : 'check-failed'); }
  save();
}
async function goto(p, route) {
  await p.page.goto(p.origin + route, {waitUntil:'domcontentloaded'});
  await visible(p.page.locator('main'));
  ok(!new URL(p.page.url()).pathname.includes('/login'), 'auth-redirect');
}
async function observed(p, method, suffix, action) {
  const [response] = await Promise.all([p.page.waitForResponse(r => r.request().method() === method && requestRoute(r, suffix)), action()]);
  stage.http.push([method, suffix.replace(/[a-f0-9-]{36}/ig,'{id}'), response.status()]); save();
  ok(response.ok(),'unexpected-http-status'); return response;
}
async function call(p, method, route, data, expect = [200,201,204]) {
  const res = await p.ctx.request.fetch(api + route, {method, data, maxRedirects:0, headers:{
    Authorization:'Bearer ' + p.token, tenant:p.tenant, 'x-fsh-app':p.client
  }});
  stage.http.push([method, route.split('?')[0].replace(/[a-f0-9-]{36}/ig,'{id}'),res.status()]);
  ok(expect.includes(res.status()), 'unexpected-http-status'); return res;
}
async function frame(p, name) {
  const page = p.page;
  ok(local(page.url()) && !new URL(page.url()).pathname.includes('login'),'unsafe-location');
  const main = page.locator('main').first();
  await visible(main); await page.evaluate(() => document.fonts.ready);
  await page.waitForTimeout(450);
  const clean = await page.evaluate((pw) => {
    const text=document.body.innerText;
    return !text.includes(pw) && !/\beyJ[A-Za-z0-9_-]{20,}\./.test(text) &&
      !/BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY|[?&](?:X-Amz-Signature|access_token|refresh_token)=/i.test(text) &&
      !Array.from(document.querySelectorAll('input[type=password]')).some(x=>x.getClientRects().length);
  },password);
  ok(clean,'frame-privacy-check');
  const filename = (p.client === 'admin'?'C02-':'C03-') + name + '.png';
  await page.screenshot({path:path.join(out,filename), animations:'disabled', mask:[
    page.getByText(/^[^\s@]+@[^\s@]+\.[^\s@]+$/), page.locator('input[type=email]'),
    page.locator('[data-sonner-toaster]'), page.locator('input[type=password]')]});
  result.frames.push({file:filename, ...await page.evaluate(()=>({lang:document.documentElement.lang,
    dir:document.documentElement.dir, dark:document.documentElement.classList.contains('dark')}))}); save();
}
async function login(client, name, port) {
  const origin='http://localhost:'+port;
  const ctx=await browser.newContext({locale:'en-US',viewport:{width:1366,height:900},serviceWorkers:'block',
    acceptDownloads:false, ignoreHTTPSErrors:false});
  await ctx.route('**/*',r=>local(r.request().url())?r.continue():r.abort());
  const page=await ctx.newPage(); page.setDefaultTimeout(15000);
  await page.goto(origin+'/login?culture=en-US');
  await page.getByLabel('Tenant').fill(name);
  await page.getByLabel('Email').fill('admin@'+name+'.com');
  await page.getByLabel('Password',{exact:true}).fill(password);
  const p={client, tenant:name, origin, ctx, page};
  const response=await observed(p,'POST','/identity/token/issue',()=>page.locator('form button[type=submit]').click());
  p.token=(await response.json()).accessToken; ok(p.token,'missing-token');
  await page.waitForURL(u=>!u.pathname.includes('/login')); await visible(page.locator('main'));
  return p;
}
async function postForm(p, suffix, selector='form button[type=submit]') {
  return observed(p,'POST',suffix,()=>p.page.locator(selector).last().click());
}
async function getId(r) {
  const data=await r.json();
  const id=typeof data === 'string'?data:(data.id||data.invoiceId||data.ticketId);
  ok(typeof id==='string' && /^[a-f\d-]{36}$/i.test(id),'missing-fixture-id'); return id;
}
async function selectAvailable(locator, value) {
  await locator.locator('option').nth(1).waitFor({state:'attached'});
  return value ? locator.selectOption(value) : locator.selectOption({index:1});
}
async function invoicePage(p, prefix, filename) {
  ok(invoice,'invoice-fixture-needed');
  const route=prefix+'/'+invoice;
  await observed(p,'GET','/invoices/'+invoice,()=>goto(p,route));
  const download=btn(p.page,/PDF/i); await visible(download);
  await frame(p,filename);
  const response=await observed(p,'GET','/invoices/'+invoice+'/pdf',()=>download.click());
  ok((await response.body()).subarray(0,5).toString()==='%PDF-', 'invalid-pdf');
}
async function run() {
  browser=await chromium.launch({channel:'chrome',headless:true});
  result.browser=browser.version(); save();
  await step('root-browser-login',async()=>{root=await login('admin','root',5173);});
  await step('tenant-browser-login',async()=>{tenant=await login('dashboard','acme',5174);});
  await step('admin-provision-tenant',async()=>{
    await goto(root,'/tenants'); const p=root.page;
    await btn(p,'New tenant').click(); await p.locator('#ct-name').fill('Harbor Service');
    await p.locator('#ct-id').fill('harbor'); await p.locator('#ct-adminEmail').fill('owner@harbor.example');
    await p.locator('#ct-adminPassword').fill(crypto.randomBytes(20).toString('base64url')+'!aA1');
    await postForm(root,'/tenants'); await p.waitForURL(u=>u.pathname.endsWith('/harbor'));
    await visible(p.getByText('Harbor Service',{exact:true})); await frame(root,'tenant-detail-en');
  });
  await step('admin-create-role',async()=>{
    const p=root.page; await goto(root,'/roles'); await btn(p,'New role').click();
    await p.locator('#cr-name').fill('Service reviewer'); await p.locator('#cr-description').fill('Synthetic service review');
    await postForm(root,'/identity/roles'); await goto(root,'/roles'); await visible(p.getByText('Service reviewer',{exact:true}));
    await frame(root,'roles-en');
  });
  await step('admin-register-webhook',async()=>{
    const p=root.page; await goto(root,'/webhooks'); await btn(p,'New subscription').click();
    await p.locator('#webhook-url').fill('https://localhost:7030/qa-unsubscribed');
    const event=p.getByRole('dialog').locator('input').last(); await event.fill('QualityFixture.NeverDispatched'); await event.press('Enter');
    await postForm(root,'/webhooks/subscriptions');
    await goto(root,'/webhooks'); await visible(p.getByText('https://localhost:7030/qa-unsubscribed',{exact:true}));
    await frame(root,'webhook-en');
  });
  await step('admin-read-audit',async()=>{
    await observed(root,'GET','/audits',()=>goto(root,'/audits'));
    await frame(root,'audit-en');
  });
  await step('invoice-synthetic-topup-and-approval-api-fixture',async()=>{
    const id=await getId(await call(tenant,'POST','billing/wallet/topup-requests',{amount:25,currency:'USD',note:'Service rehearsal'}));
    invoice=await getId(await call(root,'POST','billing/wallet/topup-requests/'+id+'/approve',{note:'Synthetic service credit'}));
  });
  await step('admin-invoice-detail-and-pdf',()=>invoicePage(root,'/billing/invoices','invoice-en'));
  await step('acme-invoice-detail-and-pdf',()=>invoicePage(tenant,'/invoices','invoice-en'));
  await step('acme-create-organization-scope-api-fixture',async()=>{
    const type=await getId(await call(tenant,'POST','organizations/types',{name:'Service group',arabicName:'مجموعة الخدمة'}));
    unit=await getId(await call(tenant,'POST','organizations/units',{name:'Service operations',arabicName:'عمليات الخدمة',
      typeId:type,code:'SVC',sortOrder:0,parentId:null}));
  });
  await step('acme-create-category',async()=>{
    const p=tenant.page; await goto(tenant,'/catalog/categories'); await btn(p,'New category').click();
    await p.locator('#category-name').fill(category); await postForm(tenant,'/categories');
    await goto(tenant,'/catalog/categories'); await visible(p.getByText(category,{exact:true})); await frame(tenant,'category-en');
  });
  await step('acme-create-sla-policy',async()=>{
    const p=tenant.page; await goto(tenant,'/tickets'); await btn(p,'Service level policies').click(); await btn(p,'New policy').click();
    await p.locator('#sla-name').fill('Service response'); await p.locator('#sla-category').fill(category);
    await p.locator('#sla-firstResponseMinutes').fill('30'); await p.locator('#sla-resolutionMinutes').fill('240');
    const form=p.locator('form').filter({has:p.locator('#sla-name')});
    await form.getByRole('button',{name:/organizational unit/i}).click();
    await p.getByRole('menuitemradio',{name:'Service operations'}).first().click();
    await postForm(tenant,'/tickets/sla/policies'); await visible(p.getByText(/Service response.*Version/i));
    const policies=await (await call(tenant,'GET','tickets/sla/policies')).json();
    ok(policies.some(x=>x.unitId===unit&&x.name==='Service response'&&x.firstResponseMinutes===30&&x.resolutionMinutes===240),'policy-readback');
    await frame(tenant,'sla-en');
  });
  await step('acme-create-ticket',async()=>{
    const p=tenant.page; await goto(tenant,'/tickets'); await btn(p,'New ticket').click();
    await p.locator('#ticket-title').fill(title); await p.locator('#ticket-description').fill('Synthetic service request for the release rehearsal.');
    await p.locator('#ticket-category').fill(category); const r=await postForm(tenant,'/tickets');
    const data=await r.json(); ticketId=typeof data==='string'?data:(data.id||data.ticketId);
    ok(ticketId,'missing-ticket'); await goto(tenant,'/tickets/'+ticketId);
    await visible(p.getByText(title,{exact:true})); await frame(tenant,'ticket-en');
  });
  await step('acme-create-approval-path',async()=>{
    const p=tenant.page; await goto(tenant,'/workflows/definitions'); await btn(p,'New approval path').click();
    await p.locator('#workflow-path-name').fill(flow); await selectAvailable(p.locator('form select').first(),unit);
    await p.locator('#workflow-step-name-0').fill('Service review'); await p.locator('fieldset select').first().selectOption('Role');
    const role=p.locator('fieldset select').nth(1); await role.locator('option').nth(1).waitFor({state:'attached'});
    const roleId=await role.locator('option').evaluateAll(os=>os.find(o=>/^admin(istrator)?$/i.test(o.label))?.value);
    await selectAvailable(role,roleId); // Leave self-approval protection at its product default.
    const res=await observed(tenant,'POST','/workflows/definitions',()=>btn(p,/^save/i).click());
    definition=await getId(res); const heading=p.getByRole('heading',{name:/Service desk review/}); await visible(heading);
    const activate=heading.locator('..').getByRole('button',{name:'Activate'});
    if(await activate.count()) await observed(tenant,'POST','/definitions/activate',()=>activate.click());
    const paths=await (await call(tenant,'GET','workflows/definitions')).json();
    ok(paths.some(x=>x.id===definition && x.active && x.preventSelfApproval),'active-protected-path');
    await frame(tenant,'approval-path-en');
  });
  await step('acme-submit-request-and-check-self-approval-denial',async()=>{
    const p=tenant.page; await goto(tenant,'/workflows/requests'); await btn(p,/new request/i).click();
    await selectAvailable(p.locator('form select'),definition); await p.locator('#workflow-subject').fill(subject);
    const res=await observed(tenant,'POST','/workflows/requests',()=>btn(p,/^create/i).click()); requestId=await getId(res);
    await observed(tenant,'POST','/requests/act',()=>btn(p,'Submit').click());
    const record=await (await call(tenant,'GET','workflows/requests/'+requestId)).json();
    const row=record.request; ok(row && row.status==='Pending','pending-readback');
    await call(tenant,'POST','workflows/requests/act',{id:requestId,expectedRevision:row.revision,action:'Approve',comment:'Self-approval check'},[403,409,422]);
    await visible(p.getByText(subject,{exact:true})); await frame(tenant,'request-en');
  });
  for(const [p,route,name] of [[root,'/tenants','tenants'],[tenant,'/catalog/categories','catalog']]){
    await step((p?.client||name)+'-arabic-dark',async()=>{
      const page=p.page; await goto(p,route);
      await page.evaluate(client=>{
        if(client==='dashboard')localStorage.setItem('fsh.theme','dark');
        else for(const key of ['Trial.One.admin.theme','GhaylStack.admin.theme'])localStorage.setItem(key,'dark');
      },p.client);
      await goto(p,route+'?culture=ar-OM');
      await page.waitForFunction(()=>document.documentElement.dir==='rtl' && document.documentElement.classList.contains('dark'));
      await frame(p,name+'-ar-dark');
    });
  }
}
run().catch(()=>{result.runner='startup-or-browser-error';}).finally(async()=>{
  await browser?.close(); save(); process.exitCode=result.runner||result.steps.some(s=>s.status!=='pass')?1:0;
});
