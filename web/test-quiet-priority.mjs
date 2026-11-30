import { createTestUsers } from './test-user-fixture.mjs';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import net from 'node:net';
import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { chromium } from '@playwright/test';
const root = path.resolve(import.meta.dirname, '..');
const work = fs.mkdtempSync(path.join(root, '.cache/quiet-priority-test-'));
const password = randomBytes(24).toString('hex');
const dll = path.join(root,'src/Cockpit.Web/bin/'+(process.env.COCKPIT_TEST_CONFIGURATION || 'Debug')+'/net10.0/Cockpit.Web.dll');
let browser;
const processes = [];
async function port() { const server = net.createServer(); await new Promise(r => server.listen(0,'127.0.0.1',r)); const p=server.address().port; await new Promise(r=>server.close(r)); return p; }
async function start(name, extra={}) {
  const p=await port(); const fd=fs.openSync(path.join(work,name+'.log'),'w');
  const usersPath = path.join(work, name + '-users.db'); createTestUsers(usersPath, password);
  const env={...process.env, Source:'simulator', Simulator__Scenario:'normal', LocalPort:String(p), History__Path:path.join(work,name+'.db'), History__SampleSeconds:'5', Access__DatabasePath:usersPath, Access__RequireLogin:'false',
    LiveTest__Enabled:'false', Control__Enabled:'true', Control__Outcome:'match', ...extra };
  const child=spawn('dotnet',[dll],{cwd:path.join(root,'src/Cockpit.Web'),env,windowsHide:true,stdio:['ignore',fd,fd]});
  processes.push(child); child.on('exit',()=>fs.closeSync(fd));
  const origin='http://127.0.0.1:'+p;
  for(let i=0;i<100;i++){ if(child.exitCode!==null) throw new Error(name+' exited; see '+work); try { if((await fetch(origin+'/health/ready')).ok) return {origin,child}; }catch{} await new Promise(r=>setTimeout(r,100)); }
  throw new Error('Start timed out: '+name);
}
async function state(api,id,expected) {
  for(let i=0;i<100;i++){ const c=await (await api.get('/api/v1/commands/'+id)).json(); if(c.state===expected)return c; await new Promise(r=>setTimeout(r,300)); } throw new Error('Expected '+expected);
}
async function stop(child) { if(child.exitCode!==null || child.signalCode!==null)return; await new Promise(r=>{child.once('exit',r);child.kill();}); }
try {
  const host = await start('priority', {Control__Enabled:'false', LiveControl__Enabled:'true', LiveControl__Armed:'true', HeatingCurve__Enabled:'false'});
  browser = await chromium.launch({headless:true, channel:'chromium'});
  let nextSendAt = 0;
  for (const mobile of [false, true]) {
    await new Promise(resolve => setTimeout(resolve, Math.max(0, nextSendAt - Date.now())));
    const context = await browser.newContext({baseURL:host.origin, viewport: mobile ? {width:390,height:844} : {width:1440,height:1000}});
    const page = await context.newPage();
    const errors = []; page.on('pageerror', e => errors.push(e.message));
    await page.goto(host.origin);
    await page.getByRole('button',{name:'Steuerung',exact:true}).click();
    await page.getByLabel('Benutzername',{exact:true}).fill('operator');
    await page.getByLabel('Passwort',{exact:true}).fill(password);
    await page.getByRole('button',{name:'Anmelden',exact:true}).click();
    await page.getByRole('button',{name:'Abmelden',exact:true}).waitFor();
    await page.getByLabel('Parameter',{exact:true}).selectOption('setQuietModePriority');
    const desired = mobile ? 0 : 1;
    await page.getByLabel(/Gewünschter Wert/).selectOption(String(desired));
    const created = page.waitForResponse(r => r.url() === host.origin+'/api/v1/commands' && r.request().method() === 'POST');
    await page.getByRole('button',{name:'Änderung prüfen',exact:true}).click();
    const command = await (await created).json();
    assert.equal(command.commandType, 'setQuietModePriority');
    const before = await (await context.request.get(host.origin+'/api/v1/snapshot')).json();
    assert.equal(before.values.find(v=>v.key==='quietModePriority').value, 1-desired);
    const confirm = page.getByRole('button',{name:'Jetzt im Simulator bestätigen',exact:true});
    await confirm.waitFor(); assert.equal(await confirm.isDisabled(),true);
    await page.getByLabel('Ich bestätige diese Änderung im Simulator.').check();
    await confirm.click();
    const observed = await state(context.request,command.id,'observedMatchingState');
    assert.equal(observed.observedValue,desired);
    nextSendAt = Date.parse(observed.sentUtc) + 31000;
    const expected = mobile ? 'Geräusch' : 'Leistung';
    await page.getByRole('button',{name:'Übersicht',exact:true}).click();
    await page.getByRole('article',{name:'Flüsterpriorität',exact:true}).getByText(expected,{exact:true}).waitFor();
    await page.getByRole('button',{name:'Anlagenmodell',exact:true}).click();
    assert.ok((await page.locator('.plant-operating-status').innerText()).includes(expected));
    await page.screenshot({path:path.join(work,`priority-${mobile?'mobile':'desktop'}.png`)});
    assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
    assert.deepEqual(errors,[]);
    await context.close();
  }
  console.log('TOP141 simulator: both directions confirmed and read back; desktop/mobile UI passed. Artifacts: '+work);
} finally {
  if(browser) await browser.close();
  for(const child of processes) await stop(child);
}
