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
const visible = loc => loc.filter({visible:true}).first().waitFor({state:'visible'});
const ok = (condition, code) => { if (!condition) throw Object.assign(new Error(), {codeSafe:code}); };
const api = 'https://localhost:7030/api/v1/';
let stage, browser, root, tenant, reviewer, reviewerRole, unit, invoice, definition, requestId, ticketId;
const title = 'Service desk rehearsal', flow = 'Service desk review', subject = 'Review service request', category = 'Service desk';
const requestRoute = (r, suffix) => new URL(r.url()).pathname.replace(/\/$/, '').endsWith(suffix);
const motions={
  'admin-provision-tenant':['C02-tenant',/^\/tenants(?:\/harbor)?$/],
  'admin-create-role':['C02-role',/^\/roles(?:\/[\da-f-]{36})?$/],
  'acme-create-category':['C03-category',/^\/catalog\/categories$/],
  'acme-create-sla-policy':['C03-sla',/^\/tickets$/],
  'acme-create-ticket':['C03-ticket',/^\/tickets(?:\/[\da-f-]{36})?$/],
  'acme-create-approval-path':['C03-path',/^\/workflows\/definitions$/],
  'acme-submit-draft-and-deny-author-approval':['C03-submit',/^\/workflows\/requests\/[\da-f-]{36}$/],
  'acme-second-reviewer-approves-in-scope':['C03-approve',/^\/workflows\/(?:tasks|requests\/[\da-f-]{36})$/]
};
async function safePixels(p) {
  if(!p || !local(p.page.url()) || new URL(p.page.url()).pathname.includes('login')) return false;
  return p.page.evaluate(secret => {
    const text=document.body.innerText;
    return !!document.querySelector('main') && !text.includes(secret) && !/\beyJ[A-Za-z0-9_-]{20,}\./.test(text) &&
      !/BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY|[?&](?:X-Amz-Signature|access_token|refresh_token)=/i.test(text) &&
      !Array.from(document.querySelectorAll('input[type=password],input[autocomplete=new-password]')).some(x=>x.getClientRects().length);
  },password);
}
function masks(page) {
  return [page.getByText(/^[^\s@]+@[^\s@]+\.[^\s@]+$/),page.locator('input[type=email]'),page.locator('[data-sonner-toaster]'),
    page.locator('input[type=password],input[autocomplete=new-password]')];
}
async function step(name, action) {
  stage = {name, http:[]}; result.steps.push(stage); save();
  const motion=motions[name], actor=name.startsWith('admin-')?root:name.includes('second-reviewer-approves')?reviewer:tenant;
  let live=true;
  const sampling=(async()=>{
    if(!motion || !actor) return;
    stage.samples=[];
    const started=Date.now();
    while(live && Date.now()-started<60000 && stage.samples.length<70){
      try {
        const url=actor.page.url();
        if(motion[1].test(new URL(url).pathname) && await safePixels(actor)){
          const bytes=await actor.page.screenshot({type:'jpeg',quality:76,mask:masks(actor.page),timeout:2500});
          if(url===actor.page.url() && await safePixels(actor)){
            const file=motion[0]+'-motion-'+String(stage.samples.length).padStart(3,'0')+'.jpg';
            fs.writeFileSync(path.join(out,file),bytes); stage.samples.push({file,ms:Date.now()-started});
          }
        }
      } catch { /* Navigation can invalidate a frame. */ }
      await new Promise(resolve=>setTimeout(resolve,180));
    }
  })();
  try { await action(); stage.status = 'pass'; }
  catch (e) { stage.status = 'hold'; stage.reason = e.codeSafe || (e.name === 'TimeoutError' ? 'element-or-response-timeout' : 'check-failed'); }
  live=false; await sampling;
  save();
}
async function goto(p, route) {
  await p.page.goto(p.origin + route, {waitUntil:'domcontentloaded'});
  await visible(p.page.locator('main'));
  ok(!new URL(p.page.url()).pathname.includes('/login'), 'auth-redirect');
}
async function observed(p, method, suffix, action) {
  stage.at = 'wait-for-' + method + '-' + suffix.replace(/[a-f0-9-]{36}/ig,'{id}');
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
  const clean = await safePixels(p);
  ok(clean,'frame-privacy-check');
  const filename = (p.client === 'admin'?'C02-':'C03-') + name + '.png';
  await page.screenshot({path:path.join(out,filename), animations:'disabled', mask:masks(page)});
  result.frames.push({file:filename, ...await page.evaluate(()=>({lang:document.documentElement.lang,
    dir:document.documentElement.dir, dark:document.documentElement.classList.contains('dark')}))}); save();
}
async function login(client, name, port, email='admin@'+name+'.com', secret=password) {
  const origin='http://localhost:'+port;
  const ctx=await browser.newContext({locale:'en-US',viewport:{width:1366,height:900},serviceWorkers:'block',
    acceptDownloads:false, ignoreHTTPSErrors:false});
  await ctx.route('**/*',r=>local(r.request().url())?r.continue():r.abort());
  const page=await ctx.newPage(); page.setDefaultTimeout(60000);
  const loginStatus={attempts:[],apiRequests:0,apiResponses:[],errors:[],failedRequests:[]}; stage.login=loginStatus;
  page.on('requestfailed',r=>{
    if(loginStatus.failedRequests.length>=12) return;
    const u=new URL(r.url()), err=r.failure()?.errorText||'unknown';
    loginStatus.failedRequests.push({origin:local(r.url())?u.origin:'blocked-external-origin',
      kind:requestRoute(r,'/identity/token/issue')?'token':r.resourceType(),
      error:/^net::ERR_[A-Z_]+$/.test(err)?err:'other'});
  });
  page.on('pageerror',err=>{if(loginStatus.errors.length<4)loginStatus.errors.push(
    ['NetworkError','TypeError','ReferenceError','SyntaxError'].includes(err.name)?err.name:'other')});
  page.on('request',r=>{if(requestRoute(r,'/identity/token/issue'))loginStatus.apiRequests++});
  page.on('response',r=>{if(requestRoute(r,'/identity/token/issue'))loginStatus.apiResponses.push(r.status())});
  const p={client, tenant:name, origin, ctx, page};
  for(const inputMode of ['click','enter']){
    await page.goto(origin+'/login?culture=en-US',{waitUntil:'load'});
    await page.locator('input#tenant').waitFor(); await page.waitForTimeout(1250);
    await page.locator('input#tenant').fill(name);
    await page.locator('input[type=email]').fill(email);
    await page.locator('input[type=password]').fill(secret);
    const button=page.locator('form button[type=submit]'), evidence={inputMode};
    loginStatus.attempts.push(evidence);
    evidence.enabled=await button.isEnabled(); evidence.valid=await page.locator('form').evaluate(f=>f.checkValidity());
    evidence.match=await page.evaluate(x=>['tenant','email','password'].every(k=>document.getElementById(k).value===x[k]),{tenant:name,email,password:secret});
    const pending=page.waitForResponse(r=>r.request().method()==='POST' && requestRoute(r,'/identity/token/issue'),{timeout:18000}).catch(()=>null);
    try { if(inputMode==='click') await button.click({timeout:8000}); else await page.locator('input[type=password]').press('Enter'); evidence.dispatched=true; }
    catch { evidence.dispatched=false; }
    const res=await pending;
    if(res?.ok()){p.token=(await res.json()).accessToken;stage.http.push(['POST','/identity/token/issue',res.status()]);break;}
  }
  if(!p.token && client==='dashboard'){
    // Isolate downstream feature coverage when the browser login form fails. Use the real
    // token endpoint and the generated dashboard's own storage adapter. Report this
    // separately; it never counts as a successful login-form check.
    const tokenRes=await ctx.request.post(api+'identity/token/issue',{data:{email,password:secret},
      headers:{tenant:name,'x-fsh-app':client},maxRedirects:0});
    stage.http.push(['POST','/identity/token/issue (fixture)',tokenRes.status()]); ok(tokenRes.ok(),'real-auth-fixture-failed');
    const issued=await tokenRes.json();p.token=issued.accessToken;
    await page.evaluate(async x=>{
      const {tokenStore}=await import('/src/auth/token-store.ts');
      tokenStore.setTenant(x.name);tokenStore.setTokens(x.access,x.refresh);
    },{name,access:issued.accessToken,refresh:issued.refreshToken});
    await page.goto(origin+'/'); loginStatus.mode='real-api-fixture';
  }else loginStatus.mode='login-form';
  ok(p.token,'missing-token');
  await page.waitForURL(u=>!u.pathname.includes('/login')); await visible(page.locator('main')); page.setDefaultTimeout(20000);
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
  const cert=new crypto.X509Certificate(fs.readFileSync(path.join(path.dirname(app),'localhost.crt')));
  ok(cert.checkHost('localhost'),'invalid-loopback-certificate');
  const spki=crypto.createHash('sha256').update(cert.publicKey.export({type:'spki',format:'der'})).digest('base64');
  browser=await chromium.launch({channel:'chrome',headless:true,args:['--ignore-certificate-errors-spki-list='+spki]});
  result.trust='Only the generated localhost development certificate public key was added to this isolated browser launch.';
  result.browser=browser.version(); save();
  await step('root-browser-login',async()=>{root=await login('admin','root',5173);});
  await step('tenant-browser-login',async()=>{tenant=await login('dashboard','acme',5174);});
  await step('verify-acme-login-form',async()=>{ok(result.steps.find(x=>x.name==='tenant-browser-login')?.login?.mode==='login-form','form-not-demonstrated');});
  await step('admin-provision-tenant',async()=>{
    await goto(root,'/tenants'); const p=root.page;
    await btn(p,'New tenant').click(); await p.locator('#ct-name').fill('Harbor Service');
    const slug=await p.locator('#ct-id').inputValue(); ok(slug==='harbor-service','generated-tenant-slug');
    await p.locator('#ct-adminEmail').fill('owner@harbor.example');
    await p.locator('#ct-adminPassword').fill(crypto.randomBytes(20).toString('base64url')+'!aA1');
    await postForm(root,'/tenants'); await p.waitForURL(u=>u.pathname.endsWith('/'+slug));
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
    // Reserved, non-resolving documentation domain. The custom event is never emitted;
    // this check exercises only subscription configuration and never sends a webhook.
    const endpoint='https://service.example.invalid/receive';
    await p.locator('#webhook-url').fill(endpoint);
    const event=p.getByRole('dialog').locator('input').last(); await event.fill('QualityFixture.NeverDispatched'); await event.press('Enter');
    await postForm(root,'/webhooks/subscriptions');
    await goto(root,'/webhooks'); await visible(p.getByText(endpoint,{exact:true}));
    await frame(root,'webhook-en');
  });
  await step('admin-read-audit',async()=>{
    await observed(root,'GET','/audits',()=>goto(root,'/audits'));
    await frame(root,'audit-en');
  });
  await step('invoice-synthetic-topup-and-approval-api-fixture',async()=>{
    const wallet=await (await call(tenant,'GET','billing/wallet/me')).json();
    ok(/^[A-Z]{3}$/.test(wallet.currency),'wallet-currency');
    const id=await getId(await call(tenant,'POST','billing/wallet/topup-requests',{amount:25,currency:wallet.currency,note:'Service rehearsal'}));
    invoice=await getId(await call(root,'POST','billing/wallet/topup-requests/'+id+'/approve',{note:'Synthetic service credit'}));
  });
  await step('admin-invoice-detail-and-pdf',()=>invoicePage(root,'/billing/invoices','invoice-en'));
  await step('acme-invoice-detail-and-pdf',()=>invoicePage(tenant,'/invoices','invoice-en'));
  await step('acme-create-organization-scope-api-fixture',async()=>{
    const type=await getId(await call(tenant,'POST','organizations/types',{name:'Service group',arabicName:'مجموعة الخدمة'}));
    unit=await getId(await call(tenant,'POST','organizations/units',{name:'Service operations',arabicName:'عمليات الخدمة',
      typeId:type,code:'SVC',sortOrder:0,parentId:null}));
    const claims=JSON.parse(Buffer.from(tenant.token.split('.')[1],'base64url'));
    const userId=claims.sub || claims['http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier'] || claims.uid;
    ok(userId,'missing-synthetic-actor');
    await call(tenant,'POST','organizations/units/'+unit+'/memberships',{id:unit,userId,isPrimary:true,
      validFromUtc:new Date(Date.now()-60000).toISOString(),validUntilUtc:null});
  });
  await step('acme-provision-scoped-second-reviewer-api-fixture',async()=>{
    const email='alice@acme.com';
    const users=await (await call(tenant,'GET','identity/users/search?search=alice')).json();
    const userId=users.items?.find(x=>x.email===email)?.id; ok(userId,'seeded-reviewer');
    const roleName='Service Approver';
    await call(tenant,'POST','identity/roles',{id:'',name:roleName,description:'Approves only service requests within the assigned unit.'});
    const roleData=await (await call(tenant,'GET','identity/roles')).json();
    reviewerRole=(Array.isArray(roleData)?roleData:roleData.items).find(x=>x.name===roleName)?.id;
    ok(reviewerRole,'missing-approver-role');
    const permission='Permissions.Workflows.Approve';
    await call(tenant,'PUT','identity/'+reviewerRole+'/permissions',{roleId:reviewerRole,permissions:[permission]});
    const roles=await (await call(tenant,'GET','identity/users/'+userId+'/roles')).json();
    ok(roles.some(x=>x.roleId===reviewerRole),'available-reviewer-role');
    await call(tenant,'POST','identity/users/'+userId+'/roles',{userId,userRoles:roles.map(r=>r.roleId===reviewerRole?{...r,enabled:true}:r)});
    const scope={id:unit,userId,validFromUtc:new Date(Date.now()-60000).toISOString(),validUntilUtc:null};
    await call(tenant,'POST','organizations/units/'+unit+'/memberships',{...scope,isPrimary:true});
    await call(tenant,'POST','organizations/units/'+unit+'/grants',{...scope,permission,includeDescendants:false});
    reviewer=await login('dashboard','acme',5174,email);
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
    await selectAvailable(role,reviewerRole || roleId); // Retain the product's self-approval protection.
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
  });
  await step('acme-attach-private-synthetic-pdf',async()=>{
    ok(requestId,'workflow-draft-needed');
    await goto(tenant,'/workflows/requests/'+requestId);
    const doc=await tenant.ctx.newPage(); await doc.setContent('<h1>Service note</h1><p>Synthetic service request.</p>');
    const bytes=await doc.pdf(); await doc.close();
    await observed(tenant,'POST','/requests/attachments',()=>tenant.page.locator('input[type=file]').setInputFiles({
      name:'service-note.pdf',mimeType:'application/pdf',buffer:bytes}));
    const record=await (await call(tenant,'GET','workflows/requests/'+requestId)).json();
    ok(record.attachments?.length===1,'attachment-readback');
    const meta=await (await call(tenant,'GET','files/'+record.attachments[0])).json();
    ok(meta.originalFileName==='service-note.pdf' && meta.visibility==='Private' && meta.sizeBytes===bytes.length,'private-pdf-readback');
    await call(root,'GET','files/'+record.attachments[0],undefined,[404]);
    await visible(tenant.page.getByText('service-note.pdf',{exact:true})); await frame(tenant,'workflow-file-en');
  });
  await step('acme-submit-draft-and-deny-author-approval',async()=>{
    const p=tenant.page; ok(requestId,'workflow-draft-needed'); await goto(tenant,'/workflows/requests/'+requestId);
    await observed(tenant,'POST','/requests/act',()=>btn(p,'Submit').click());
    const record=await (await call(tenant,'GET','workflows/requests/'+requestId)).json();
    const row=record.request; ok(row && row.status==='Pending','pending-readback');
    await call(tenant,'POST','workflows/requests/act',{id:requestId,expectedRevision:row.revision,action:'Approve',comment:'Self-approval check'},[403,409,422]);
    await visible(p.getByText(subject,{exact:true})); await frame(tenant,'request-en');
  });
  await step('acme-second-reviewer-approves-in-scope',async()=>{
    ok(reviewer && requestId, 'scoped-reviewer-and-request-needed');
    await goto(reviewer,'/workflows/tasks');
    await reviewer.page.getByRole('link',{name:new RegExp(subject)}).click();
    await reviewer.page.locator('#workflow-comment').fill('Checked by the service reviewer.');
    await observed(reviewer,'POST','/requests/act',()=>btn(reviewer.page,'Approve').click());
    const record=await (await call(tenant,'GET','workflows/requests/'+requestId)).json();
    ok(record.request.status==='Approved' && record.history.some(h=>h.action==='Approve'),'approved-history-readback');
    await goto(tenant,'/workflows/requests/'+requestId);
    await visible(tenant.page.getByText('Checked by the service reviewer.',{exact:true})); await frame(tenant,'approval-en');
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
