// Requires Playwright and a local Chromium browser. Uses only a fresh TEST directory.
const { chromium } = require('playwright');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { randomBytes } = require('node:crypto');
const { join } = require('node:path');
const fs = require('node:fs/promises');
const { tmpdir } = require('node:os');
const assert = require('node:assert/strict');
const { setTimeout: wait } = require('node:timers/promises');
const { createServer } = require('node:net');
(async () => {
  const root = await fs.mkdtemp(join(tmpdir(),'controller-ui-'));
  const output = join(__dirname,'../.test-output/dashboard');
  await fs.mkdir(output,{recursive:true});
  const socket = createServer().listen(0,'127.0.0.1');
  await once(socket,'listening');
  const port = socket.address().port;
  socket.close();
  const password = randomBytes(32).toString('base64');
  const child = spawn(join(__dirname,'../ExperimentController/bin/Release/net8.0-windows/ExperimentController.exe'),[],{
    windowsHide:true, stdio:'inherit', env:{...process.env,EXP_MODE:'TEST',EXP_PORT:String(port),
      EXP_ADMIN_PASSWORD:password,EXP_DATA_ROOT:root,EXP_REMOTE_ORIGIN:'',EXP_FFMPEG_PATH:''}
  });
  let browser;
  const errors=[];
  try {
    browser=await chromium.launch({channel:process.env.BROWSER_CHANNEL||'chrome',headless:true});
    const url='http://127.0.0.1:'+port;
    for(let i=0;i<60;i++) { try{if((await fetch(url)).ok)break;}catch{} await wait(150); }
    const desktop=await browser.newPage({viewport:{width:1440,height:960}});
    async function login(page){
      page.on('pageerror',error=>errors.push(error.message));
      page.setDefaultTimeout(6000);
      await page.goto(url);
      await page.fill('[name=password]',password);
      await page.click('#login button');
      await page.waitForSelector('.agent');
    }
    await login(desktop);
    await desktop.click('[data-new]');
    await desktop.selectOption('[name=agent]','ceo');
    await desktop.check('[name=plan]');
    await desktop.fill('[name=goal]','실험 기록 검토 업무 위임');
    await desktop.click('button[value=dispatch]');
    await desktop.waitForSelector('dialog',{state:'hidden'});
    await desktop.click('nav a[href="#finance"]');
    await desktop.fill('[name=balanceEth]','0.05');
    await desktop.fill('[name=priceUsd]','2000');
    await desktop.fill('form[data-finance="quote"] [name=basisUsd]','100');
    await desktop.click('form[data-finance="quote"] button');
    await desktop.waitForSelector('[data-chart] svg');
    await desktop.click('nav a[href="#agents"]');
    await desktop.click('[data-agent="claude"]');
    await desktop.click('summary');
    await desktop.fill('[name=window]','7d');
    await desktop.fill('[name=percent]','12.5');
    await desktop.check('[name=estimate]');
    await desktop.click('form[data-usage] button');
    await desktop.waitForSelector('text=추정 12.5%');
    await desktop.click('nav a[href="#ceo"]');
    await desktop.fill('#note textarea','테스트 관제 흐름 점검');
    await desktop.click('#note button');
    await desktop.waitForSelector('p.preserve');
    await desktop.click('nav a[href="#archive"]');
    await desktop.click('#archive-report button');
    await desktop.waitForSelector('a[download],a[href$="download"]');
    await desktop.click('nav a[href="#home"]');
    await wait(4200);
    await desktop.click('#refresh');
    await desktop.waitForSelector('.jobs tr .COMPLETED');
    assert.equal(await desktop.locator('.jobs img').count(),0);
    const mobile=await browser.newPage({viewport:{width:390,height:844},isMobile:true,hasTouch:true});
    await login(mobile);
    for (const [name,p] of [['desktop',desktop],['mobile',mobile]]) {
      for (const route of ['home','agents','ceo','tasks','finance','timeline','archive','system']) {
        await p.click('nav a[href="#'+route+'"]');
        await p.waitForSelector('a[aria-current=page][href="#'+route+'"]');
        await wait(210);
        const overflow=await p.evaluate(()=>document.documentElement.scrollWidth-innerWidth);
        if(overflow>1) errors.push(name+route+' overflow '+overflow);
        if(route==='home' || route==='finance') await p.screenshot({path:join(output,name+'-'+route+'.png'),fullPage:true});
      }
    }
    await mobile.click('#stop');
    await mobile.waitForSelector('#notice');
    await desktop.click('#refresh');
    await desktop.waitForSelector('#notice');
    desktop.on('dialog',dialog=>dialog.accept());
    await desktop.click('#stop');
    await desktop.waitForSelector('#notice',{state:'hidden'});
    await desktop.click('#logout');
    await desktop.waitForSelector('#login');
    assert.deepEqual(errors,[]);
    console.log('PASS authenticated browser flows at 1440 and 390 pixels');
  } finally {
    await browser?.close();
    if(child.exitCode==null && !child.signalCode) { const exit=once(child,'exit'); child.kill(); await exit; }
    await fs.rm(root,{recursive:true,force:true,maxRetries:5});
  }
})().catch(e=>{ console.error(e);process.exitCode=1; });
