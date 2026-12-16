import {test,expect} from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';
import path from 'node:path';

const shot = async (page,label)=>{
  if(process.env.PREVIEW_SCREENSHOTS)
    await page.screenshot({path:path.resolve(process.env.PREVIEW_SCREENSHOTS,label+'.png'),fullPage:true});
};
const accessible = async page => {
  const {violations} = await new AxeBuilder({page}).withTags(['wcag2a','wcag2aa','wcag21a','wcag21aa']).analyze();
  expect(violations.map(v=>[v.id,v.nodes.map(n=>n.target)])).toEqual([]);
};
for(const width of [1360,375]){
  test('member payment and receipt '+width,async({page})=>{
    const errors=[];
    page.on('pageerror', e=>errors.push(e.message));
    page.on('console',m=>{ if(m.type()==='error') console.error(m.text().slice(0,220)); });
    const button=name=>page.getByRole('button',{name,exact:true});
    const click=async name=>{ await button(name).click(); };
    await page.setViewportSize({width,height:850});
    await page.goto('/');
    await expect(button('Sign In as Alice')).toBeVisible();
    await shot(page,'welcome-'+width);
    await accessible(page);
    await click('Sign In as Alice');
    await click('Create Wallet');
    await click('Request Funding');
    await click('Check Status');
    const amount=page.getByLabel('Amount (dUSDC)');
    await expect(amount).toHaveValue('2.50');
    await shot(page,'wallet-'+width);
    await amount.fill('9.99');
    await click('Save Exact Review');
    await expect(page.getByRole('alert')).toContainText('cover the payment');
    await expect(amount).toHaveValue('9.99');
    await click('Dismiss');
    await amount.fill('2.50');
    await click('Save Exact Review');
    await expect(page.getByText('2.75 dUSDC')).toBeVisible();
    await shot(page,'review-'+width);
    await accessible(page);
    await click('Simulate Authorization');
    await click('Simulate Signing');
    await expect(page.getByRole('heading',{name:/Pending/})).toBeVisible();
    await click('Check Status');
    await expect(page.locator('.entry').first()).toContainText('Confirmed');
    await click('Switch to Bob');
    await expect(page.locator('.balance .big')).toContainText('2.5 ');
    const receipt=page.locator('.entry').first();
    await receipt.focus();
    await page.keyboard.press('Enter');
    await expect(page.getByRole('dialog')).toContainText('Received');
    await shot(page,'receipt-'+width);
    await accessible(page);
    await page.keyboard.press('Escape');
    await expect(receipt).toBeFocused();
    expect(await page.evaluate(()=>document.body.scrollWidth<=window.innerWidth)).toBe(true);
    await click('Sign Out');
    await expect(button('Sign In as Alice')).toBeVisible();
    expect(errors).toEqual([]);
  });
}
test('reject cross-origin, missing CSRF and cross-session mutations', async({request,baseURL,playwright})=>{
  const headers={'X-Wallet':'1'};
  const {csrf,view}=await (await request.get('/wallet',{headers})).json();
  const data={action:'login',version:view.version};
  const send=(ctx,origin,token)=>ctx.post('/wallet',{data,headers:{...headers,'Origin':origin,'X-CSRF':token}});
  expect((await send(request,'https://other.example',csrf)).status()).toBe(403);
  expect((await send(request,baseURL,'')).status()).toBe(403);
  const other=await playwright.request.newContext({baseURL,ignoreHTTPSErrors:true});
  try{
    await other.get('/wallet',{headers});
    expect((await send(other,baseURL,csrf)).status()).toBe(403);
  } finally { await other.dispose(); }
  expect((await send(request,baseURL,csrf)).status()).toBe(200);
  expect((await send(request,baseURL,csrf)).status()).toBe(409);
});
