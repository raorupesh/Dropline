import { chromium } from 'playwright-core';
import { createRequire } from 'node:module';
import { randomUUID } from 'node:crypto';
import assert from 'node:assert/strict';
import { mkdirSync } from 'node:fs';

const axe = createRequire(import.meta.url).resolve('axe-core/axe.min.js');
const output = '.local/release-preview';

export async function testStorefront(origin) {
  assert.equal(new URL(origin).hostname, 'localhost');
  mkdirSync(output,{recursive:true});
  const browser = await chromium.launch({channel:process.env.DROPLINE_BROWSER || 'chrome'});
  const errors = [];
  try {
    const context = await browser.newContext({viewport:{width:1360,height:910},locale:'en-US'});
    await context.addInitScript({path:axe});
    const page = await context.newPage();
    page.on('pageerror',e=>errors.push(e.name));
    page.setDefaultTimeout(25000);
    const button = name => page.getByRole('button',{name});
    const scrollCheck = async () => {
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'Horizontal overflow');
    };
    async function audit(stage) {
      await scrollCheck();
      const violations = await page.evaluate(async()=> {
        const result = await window.axe.run({runOnly:{type:'tag',values:['wcag2a','wcag2aa','wcag21a','wcag21aa','wcag22aa']}});
        return result.violations.map(v=>[v.id,v.nodes.map(n=>n.target)]);
      });
      console.log(stage, JSON.stringify(violations));
      if (violations.length) errors.push(stage);
    }
    await page.goto(origin);
    const ridge = page.getByRole('article',{name:'Ridge Runner'});
    const tide = page.getByRole('article',{name:'Tide Low'});
    await ridge.getByText('Live',{exact:true}).waitFor();
    await tide.getByText('Upcoming',{exact:true}).waitFor();
    await page.evaluate(()=>Promise.all(Array.from(document.images,img=>img.decode())));
    await page.screenshot({path:output+'/storefront.png',fullPage:true});
    await audit('catalog');
    await page.keyboard.press('Tab');
    assert.ok(await page.locator('.skip:focus').count());
    await page.keyboard.press('Enter');
    assert.ok(await page.locator('#releases:focus').count());
    await button('How it works').click();
    await audit('instructions');
    await page.keyboard.press('Escape');
    assert.ok(await page.locator('#guide:focus').count());
    await page.setViewportSize({width:390,height:844});
    await page.screenshot({path:output+'/mobile.png',fullPage:true});
    await audit('mobile catalog');
    await page.setViewportSize({width:320,height:700});
    await scrollCheck();
    await ridge.getByRole('button').click();
    await audit('account dialog');
    await page.getByLabel('Email',{exact:true}).fill(randomUUID()+'@example.test');
    await page.getByLabel('Password',{exact:true}).fill('Local-'+randomUUID());
    await button('Create demo account').click();
    await button('Sign out').waitFor();
    await page.getByText('My agents',{exact:true}).click();
    await page.getByText('Spending permissions and approvals',{exact:true}).click();
    await audit('agent panels');
    await page.getByText('Spending permissions and approvals',{exact:true}).click();
    await page.getByText('My agents',{exact:true}).click();
    await page.setViewportSize({width:1360,height:910});
    async function reserve() {
      await button('Join queue · Ridge').click();
      await button('Reserve one pair · Ridge').click();
      await button('Cancel hold · Ridge').waitFor();
    }
    await reserve();
    await audit('hold');
    await page.screenshot({path:output+'/hold.png',fullPage:true});
    await page.reload();
    await button('Cancel hold · Ridge').click();
    await ridge.getByText(/Hold cancelled/).waitFor();
    await reserve();
    let key;
    await page.route('**/api/v1/checkout',async route=>{
      const attempt = route.request().headers()['idempotency-key'];
      if (key) {
        if (!attempt || key!==attempt) errors.push('changed checkout key');
        return route.continue();
      }
      key=attempt;
      const result=await route.fetch();
      if (result.status()!==202) errors.push('first checkout failed');
      await route.abort('failed');
    });
    await button('Simulate checkout · Ridge').click();
    await ridge.getByText(/Connection interrupted/).waitFor();
    assert.ok(key);
    assert.ok(await ridge.getByRole('timer').innerText());
    await button('Simulate checkout · Ridge').click();
    await ridge.getByText(/Demo order fulfilled/).waitFor();
    await audit('fulfilled');
    await button('Sign out').click();
    await button(/^Sign in$/).waitFor();
    await page.route('**/api/v1/drops',async route=>{
      const response=await route.fetch();
      const drops=await response.json();
      for(const item of drops) Object.assign(item,{soldOut:true,available:0,state:'sold_out'});
      await route.fulfill({response,json:drops});
    });
    await page.reload();
    await ridge.locator('b').filter({hasText:'Sold out'}).waitFor();
    assert.equal(await ridge.getByRole('button').count(),0);
    assert.deepEqual(errors,[]);
    console.log('Browser checks passed on '+browser.version());
  } finally { await browser.close(); }
}
