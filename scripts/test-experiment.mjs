import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { setTimeout as wait } from 'node:timers/promises';
import assert from 'node:assert/strict';
import { createServer } from 'node:net';
import { request } from 'node:http';

const root = await mkdtemp(join(tmpdir(), 'experiment-check-'));
const exe = fileURLToPath(new URL('../ExperimentController/bin/Release/net8.0-windows/ExperimentController.exe', import.meta.url));
const socket = createServer().listen(0, '127.0.0.1');
await once(socket, 'listening');
const port = socket.address().port;
socket.close();
const base = 'http://127.0.0.1:' + port;
const password = randomBytes(32).toString('base64');
let child, cookie, csrf;
const env = Object.fromEntries(Object.entries(process.env).filter(([k]) => !k.startsWith('EXP_')));
async function start(mode='TEST') {
    child = spawn(exe, [], { windowsHide:true, stdio:'inherit', env: { ...env, EXP_MODE:mode,
        EXP_PORT:String(port), EXP_ADMIN_PASSWORD:password, EXP_DATA_ROOT:root,
        EXP_REMOTE_ORIGIN:'https://controller.example' } });
    for (let i=0; i<100; i++) {
        if (child.exitCode != null) throw Error('Server failed');
        try {
            if ((await fetch(base + '/api/state')).status === 401) return;
        } catch {}
        await wait(150);
    }
    throw Error('Server timeout');
}
async function stop() {
    if (!child || child.exitCode != null || child.signalCode) return;
    const done = once(child, 'exit');
    child.kill();
    await done;
}
async function call(path, body, expected=200, extra={}) {
    const r = await fetch(base + '/api/' + path, {
        method: body === undefined ? 'GET' : 'POST',
        headers: { 'Content-Type':'application/json', 'X-Experiment':'1', Cookie:cookie || '', 'X-CSRF':csrf || '', ...extra },
        body: JSON.stringify(body)
    });
    const raw = await r.text();
    assert.equal(r.status,expected,path + ' ' + r.status + ' ' + raw.slice(0,150));
    if (r.headers.has('set-cookie')) cookie = r.headers.get('set-cookie').split(';')[0];
    if (r.headers.has('x-csrf')) csrf = r.headers.get('x-csrf');
    return raw && r.headers.get('content-type')?.includes('json') ? JSON.parse(raw) : raw;
}
async function auth() { await call('login',{password}); return call('state'); }
// Exercise the reverse proxy contract on loopback without contacting any remote system.
async function proxyLogin(host, origin) {
    return new Promise((resolve,reject)=>{
        const req=request(base+'/api/login',{method:'POST',headers:{
            Host:host,Origin:origin,'Content-Type':'application/json','X-Experiment':'1'
        }}, res=>{ res.resume(); resolve(res); });
        req.on('error',reject);
        req.end(JSON.stringify({password}));
    });
}
try {
    await start();
    assert.equal((await proxyLogin('unregistered.example','https://unregistered.example')).statusCode,403);
    assert.equal((await proxyLogin('controller.example','http://controller.example')).statusCode,403);
    const remote=await proxyLogin('controller.example','https://controller.example');
    assert.equal(remote.statusCode,200);
    for(const field of ['secure','httponly','samesite=strict','path=/api'])
        assert.ok(remote.headers['set-cookie'][0].toLowerCase().includes(field));
    console.log('PASS proxy host, HTTPS origin and secure cookie attributes on loopback');
    await call('state',undefined,401);
    await call('events?format=csv',undefined,401);
    await call('login',{password:'bad'},401);
    await call('login',{password},403,{Origin:'https://other.example'});
    assert.equal((await auth()).finance.assetsUsd,null);
    await call('stop',{},403,{'X-CSRF':'wrong'});
    const plan = await call('tasks',{agent:'ceo',goal:'위임 확인',plan:true,priority:4,dispatch:true});
    for (let i=0;i<30;i++) {
        const state = await call('state');
        if (state.tasks.length === 2 && state.tasks.every(t => t.status === 'COMPLETED')) break;
        await wait(300);
    }
    assert.equal((await call('state')).tasks[1]?.status,'COMPLETED');
    assert.match(await call('results/'+plan.id),/gpt/);
    await call('usage/claude',{usedPercent:30,estimate:true,window:'7d'});
    await call('notes',{kind:'STRATEGY',text:'검토 기록'});
    await call('tasks',{agent:'gpt',goal:'password=fixture'},400);
    await call('finance/quote',{balanceEth:'0.1',priceUsd:'1200',basisUsd:'100',source:'TEST'});
    await call('finance/entry',{kind:'INFRA',usd:'2.5'});
    assert.equal((await call('state')).finance.netUsd,20);
    assert.match(await call('events?type=COMPLETED&format=csv'),/COMPLETED/);
    assert.equal((await call('events?type=DELEGATION&format=json')).length,1);
    const report = await call('archive/report',{date:(await call('state')).archive.localDate});
    assert.match(await call('archive/'+report.id+'/download'),/countsByType/);
    await call('stop',{});
    await call('tasks',{agent:'gpt',goal:'blocked',dispatch:true},409);
    await stop();
    await start();
    assert.equal((await auth()).stopped,true);
    await call('resume',{});
    await call('logout',{},204);
    await call('state',undefined,401);
    await stop();
    // Without credentials, LIVE exercises only the offline human handoff.
    await start('LIVE');
    const clean = await auth();
    assert.equal(clean.tasks.length,0);
    assert.ok(clean.agents.every(a => a.mode === 'MANUAL'));
    const manual = await call('tasks',{agent:'gemini',goal:'복구 검사',dispatch:true});
    await call('tasks/'+manual.id,{action:'start'});
    await stop();
    await start('LIVE');
    assert.equal((await auth()).tasks[0].status,'BLOCKED');
    console.log('PASS HTTP authentication, CSRF, delegation, exports, reports, finance, stop latch, offline LIVE recovery');
} finally {
    await stop();
    await rm(root,{recursive:true,force:true,maxRetries:4});
}
