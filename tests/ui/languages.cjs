const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const path=require('node:path');
const {pathToFileURL}=require('node:url');
require('../../ui/locale.js');
const slots=s=>(s.match(/\{[^}]+\}/g)||[]).sort();
for(const [k,row] of Object.entries(globalThis.LanternLexicon)){
 assert.equal(row.length,4,k);
 for(const t of row){
  assert.ok(t.trim()&&!/[<>"]/.test(t),k);
  assert.deepEqual(slots(k),slots(t),k);
 }
 assert.doesNotMatch(row[1],/[\p{Script=Han}\p{Script=Katakana}\p{Script=Hiragana}\p{Script=Hangul}]/u,k);
 assert.doesNotMatch(row[2],/[这请传输载发选择码开连对认问题设备记录验览语统]/u,k);
 assert.doesNotMatch(row[3],/[\p{Script=Han}\p{Script=Katakana}\p{Script=Hiragana}]/u,k);
}
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.PLAYWRIGHT_EXECUTABLE_PATH||undefined});
 try{
 const p=await browser.newPage({viewport:{width:750,height:650},reducedMotion:'reduce'});
 p.setDefaultTimeout(4000);
 const errors=[];
 p.on('pageerror',e=>{console.error(e.message);errors.push(e.message)});
 await p.goto(pathToFileURL(path.resolve(__dirname,'../../ui/index.html')).href);
 const tab=async name=>p.evaluate(n=>window.lantern.openTab(n),name);
 for(const code of ['en','ja','ko','zh-Hant','zh-Hans']){
  await tab('settings');
  await p.locator('select[data-setting="language"]').selectOption(code);
  assert.equal(await p.locator('html').getAttribute('lang'),code);
  for(const name of ['settings','transfer','progress','history']){
   await tab(name);
   const s=await p.evaluate(()=>[document.title,document.body.innerText,...Array.from(document.querySelectorAll('[aria-label],[placeholder],[title]'),e=>[e.ariaLabel,e.placeholder,e.title].join(' '))].join(' '));
   if(code==='en'||code==='ko')assert.doesNotMatch(s,/[\p{Script=Han}\p{Script=Katakana}\p{Script=Hiragana}]/u,code+' '+name+' '+s.match(/.{0,14}[\p{Script=Han}].{0,20}/gu));
   if(code==='ja'||code==='zh-Hant')assert.doesNotMatch(s,/[这请传输载发选择码开连对认问题设备记录]/u,code+' '+name+' '+s.match(/.{0,14}[这请传输载发选择码开连对认问题设备记录].{0,20}/gu));
   assert.ok(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
  }
  await p.reload();
  assert.equal(await p.locator('html').getAttribute('lang'),code);
 }
 assert.deepEqual(errors,[]);
 console.log('PASS five languages, navigation, attributes, persistence and placeholders');
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
