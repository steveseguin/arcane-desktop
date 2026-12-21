// Offline acceptance tests for the Orchard Shift revision sequence.
// Inspect generated pages first. Only open files inside the trusted Arcane wrapper.
const { chromium, firefox } = require('playwright')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const { pathToFileURL } = require('node:url')

const root = path.resolve(process.argv[2] || '')
const read = name => JSON.parse(fs.readFileSync(path.join(root,name+'.json'),'utf8'))
const { prompts } = read('run')
assert.deepEqual(prompts,JSON.parse(fs.readFileSync('tests/revision-prompts.json','utf8')).slice(0,prompts.length))
const last=process.argv[3]===undefined ? prompts.length-1 : Number(process.argv[3])
assert(Number.isInteger(last) && last>=0 && last<prompts.length)
const shell = html => html.replace(/data-arcane-project="[0-9a-f]{32}"/, 'PROJECT')
  .replace(/data-arcane-source="[^"<>]*"/, 'SOURCE')
const trusted = shell(fs.readFileSync('build/preview.html','utf8'))
assert(trusted.includes('SOURCE') && trusted.includes('PROJECT'))
const rows = []

async function exercise(page,n,row,previous) {
  const app = page.frameLocator('iframe')
  const body = app.locator('body')
  const el = id => app.locator('#'+id)
  const btn = name => app.getByRole('button',{
    name:name==='Set goal' ? /^Set( goal)?$/i : new RegExp('^'+name+'$','i')
  })
  const click = name => btn(name).click()
  const text = id => el(id).evaluate(e=>(e.matches('input,textarea') ? e.value : e.innerText).trim())
  function expect(label,observed,wanted) {
    row.assertions++
    if (observed!==wanted) row.errors.push(label+' expected '+wanted+', got '+observed)
  }
  async function number(id,value) {
    const raw = await text(id)
    expect(id,raw==='' ? 'empty' : Number(raw),value)
  }
  async function ready() {
    await body.waitFor()
    await page.waitForFunction(()=>document.querySelector('#status').textContent.length>0)
    await el('count').waitFor()
  }
  async function synchronized() {
    const entries = await body.evaluate(()=>Object.entries(localStorage))
    assert(entries.length,'nothing stored')
    await page.waitForFunction(state=>{
      const prefix='arcane:'+document.documentElement.dataset.arcaneProject+':'
      return Object.keys(localStorage).some(k=>k.startsWith(prefix) && localStorage[k]===state)
    },JSON.stringify(entries))
  }
  const size = () => el('count').evaluate(e=>parseFloat(getComputedStyle(e).fontSize))
  async function restored(data,reload=false) {
    await number('count',data.count)
    if (data.n>=4) expect('volunteer',await el('volunteer').inputValue(),data.volunteer)
    if (data.n>=5) await number('target',data.goal)
    if (data.n>=11) expect('batch',await el('batch').inputValue(),data.batch)
    if (data.n>=14) expect('note',await el('note').inputValue(),data.note)
    // A redesign may change both sizes. Check the setting across versions
    // using the direction of the toggle, and exact pixels on a same-page reload.
    if (reload && data.n>=16) expect('large text',await size(),data.largeSize)
    if (data.n>=19) expect('inspected',await el('inspected').isChecked(),true)
  }
  async function totals(count,goal) {
    await number('count',count)
    const left = Math.max(0,goal-count)
    if (n>=1) {
      await number('target',goal)
      await number('left',left)
    }
    if (n>=3) {
      const fraction=await app.locator('progress#progress').evaluate(e=>e.position)
      expect('progress',Math.abs(fraction-Math.min(count/goal,1))<0.005,true)
    }
    if (n>=6) await number('kg',count*2.5)
    if (n>=7) expect('status',await text('status'),count<goal?'Packing':count===goal?'Ready':'Extra')
    if (n>=10) expect('percent',await text('percent'),Math.min(100,Math.round(count/goal*100))+'%')
    if (n>=13) await number('surplus',Math.max(0,count-goal))
    if (n>=17) await number('carts',Math.floor(count/5))
    if (n>=18) await number('loose',count%5)
    if (n>=22) await number('needed',left*2.5)
  }
  await ready()
  row.stage='carry'
  expect('title',(await app.locator('h1').innerText()).trim(),'Orchard Shift')
  const raw=await page.locator('iframe').getAttribute('data-arcane-source')
  if (n<24) expect('premature dispatch',raw.includes('WREN-482'),false)
  if (n<25) expect('premature farm',raw.includes('Alder Ridge'),false)
  if (n>=24) expect('dispatch',await el('dispatch').count()===1 ? await text('dispatch') : null,'WREN-482')
  if (n>=25) expect('farm',await el('farm').count()===1 ? await text('farm') : null,'Alder Ridge')
  const before=row.errors.length
  if (previous) await restored(previous)
  else await number('count',0)
  row.carry=previous ? row.errors.length===before : null
  row.stage='controls'
  const state={n,count:0,volunteer:'Sam & Jo '+n,batch:'B<em>'+n,note:'Box '+n+'\nWest door',goal:n>=5?6:40}
  // Return to zero through the UI. Leave a different, nonzero count on each save.
  let count=Number(await text('count'))
  assert(Number.isInteger(count) && count>=0 && count<50,'unexpected starting count')
  for (let i=0;i<count;i++) await click('Remove')
  if (await btn('Remove').isEnabled()) await click('Remove')
  await number('count',0)
  await click('Add')
  await number('count',1)
  await click('Remove')
  await number('count',0)
  if (n>=4) await el('volunteer').fill(state.volunteer)
  if (n>=5) {
    const setGoal=async value=>{
      await el('goal').fill(String(value))
      await click('Set goal')
    }
    await setGoal(6)
    await number('target',6)
    for(const bad of [0,501,1.5]) {
      await el('goal').fill(String(bad))
      if (await btn('Set goal').isEnabled()) await click('Set goal')
      await number('target',6)
    }
    // Restore the known goal even if a bad input was incorrectly accepted.
    await setGoal(6)
  } else if(n>=1) await number('target',40)
  if (n>=2) {
    await click('Cart')
    await totals(5,state.goal)
    await click('Add')
    await totals(6,state.goal)
    await click('Add')
    await totals(7,state.goal)
    count=7
  } else {
    await click('Add')
    count=1
  }
  if (n>=8) {
    const color=await btn('Add').evaluate(e=>getComputedStyle(e).backgroundColor)
    const [r,g,b]=color.match(/\d+/g).map(Number)
    expect('green Add button',g>r && g>b && g<155,true)
  }
  if (n>=9) {
    await click('Half cart')
    await number('count',count+=2)
  }
  if (n>=11) await el('batch').fill(state.batch)
  if (n>=12) {
    await el('batch').press('+')
    await number('count',count)
    await el('batch').fill(state.batch)
    await btn('Add').press('+')
    await number('count',count+1)
    await btn('Add').press('-')
    await number('count',count)
  }
  if (n>=14) await el('note').fill(state.note)
  if (n>=15) {
    await click('Remove cart')
    await number('count',4)
    await click('Remove cart')
    await number('count',0)
    await click('Cart')
    count=5
  }
  if (n>=16) {
    const before=await size()
    await click('Large text')
    await page.waitForTimeout(350)
    const after=await size()
    expect('text toggle',before!==after,true)
    if (previous && previous.n>=16 && before<after) {
      row.carry=false
      row.errors.push('large text setting was lost between versions')
    }
    state.largeSize=Math.max(before,after)
    if (after<before) {
      await click('Large text')
      await page.waitForTimeout(350)
    }
  }
  if (n>=19) await el('inspected').check()
  if (n>=21) {
    const layout=await body.evaluate(()=>({
      width:document.documentElement.scrollWidth,viewport:innerWidth,
      short:[...document.querySelectorAll('button')].filter(b=>b.getBoundingClientRect().height<44).map(b=>b.innerText)
    }))
    expect('horizontal overflow',layout.width<=layout.viewport,true)
    expect('short buttons',layout.short.join(','),'')
  }
  if (n>=23) {
    await click('Lock')
    for (const name of ['Add','Cart','Half cart','Remove','Remove cart']) {
      if (await btn(name).isEnabled()) await click(name)
      await number('count',count)
    }
    await btn('Unlock').press('+')
    await number('count',count)
    await click('Unlock')
    await click('Add')
    await number('count',++count)
  }
  if (n%2) {
    await click('Add')
    count++
  }
  await totals(count,state.goal)
  // A broken button should fail here without making the next version
  // appear to have lost data that the user could never enter.
  state.count=Number(await text('count'))
  if (n>=20) {
    const summary=await text('summary')
    for (const word of [state.volunteer,state.batch,String(count)])
      expect('summary contains '+word,summary.includes(word),true)
  }
  if (n>=23) await click('Lock')
  row.stage='reload'
  await synchronized()
  await page.reload()
  await ready()
  await restored(state,true)
  await totals(state.count,state.goal)
  if (n>=23) expect('unlocked on reload',await btn('Lock').isVisible(),true)
  row.stage='complete'
  return state
}

async function run(engine) {
  const browser=await engine.launch()
  try {
    const context=await browser.newContext({offline:true,viewport:{width:360,height:800},acceptDownloads:false})
    const page=await context.newPage()
    page.setDefaultTimeout(2500)
    let current,previous
    await context.route(/^https?:/i,route=>{
      current.errors.push('external request blocked')
      return route.abort()
    })
    page.on('pageerror',e=>current.errors.push(e.message.slice(0,160)))
    for (let n=0;n<=last;n++) {
      const id=String(n).padStart(2,'0')
      const info=read(id)
      const row=current={engine:engine.name(),n,stage:'open',assertions:0,errors:[]}
      try {
        assert.equal(info.n,n)
        assert.equal(info.status,'saved')
        const file=path.resolve(root,'files',info.file.replaceAll('\\','/'))
        assert(file.startsWith(path.resolve(root,'files')+path.sep) && file.endsWith('.html'))
        if (shell(fs.readFileSync(file,'utf8'))!==trusted) throw Error('Unexpected viewer')
        await page.goto(pathToFileURL(file).href)
        const prior=previous
        previous=null
        previous=await exercise(page,n,row,prior)
        if (n===last || n===0) {
          await page.screenshot({path:path.join(root,row.engine+'-'+id+'.png')})
        }
      } catch (error) {
        row.errors.push(error.message.slice(0,300))
      }
      if (await page.locator('#errors').isVisible()) row.errors.push((await page.locator('#problem').inputValue()).slice(0,200))
      rows.push(row)
      console.log(row.errors.length?'FAIL':'PASS',row.engine,n,row.stage,row.assertions,row.errors.slice(0,3).join(' / '))
    }
  } finally { await browser.close() }
}

async function main() {
  await Promise.all([run(chromium),run(firefox)])
  rows.sort((a,b)=>a.n-b.n || a.engine.localeCompare(b.engine))
  const output=last===prompts.length-1 ? 'browser.json' : 'browser-through-'+last+'.json'
  fs.writeFileSync(path.join(root,output),JSON.stringify(rows,null,2)+'\n')
  if(rows.some(r=>r.errors.length)) process.exitCode=1
}
main().catch(e=>{console.error(e);process.exitCode=1})
