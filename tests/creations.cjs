// Run after build.ps1 -Test with Playwright available to Node.
const {chromium, firefox} = require('playwright')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const {pathToFileURL} = require('node:url')

function checkMesh(text) {
  const vertices = Array.from(text.matchAll(/vertex ([\d.]+) ([\d.]+) ([\d.]+)/g), m=>m.slice(1).map(Number))
  assert.equal(vertices.length, 84)
  const edges = new Map()
  let volume = 0
  for(let i=0; i<vertices.length; i+=3) {
    const [a,b,c] = vertices.slice(i,i+3)
    for (const [u,v] of [[a,b],[b,c],[c,a]]) {
      const key = u+'|'+v
      assert(!edges.has(key))
      edges.set(key,v+'|'+u)
    }
    volume += a[0]*(b[1]*c[2]-b[2]*c[1])+a[1]*(b[2]*c[0]-b[0]*c[2])+a[2]*(b[0]*c[1]-b[1]*c[0])
  }
  for (const reverse of edges.values()) assert(edges.has(reverse))
  assert.equal(volume/6,120*60*20-116*56*18)
}

async function run(engine) {
  const browser = await engine.launch()
  try {
    const page = await browser.newPage({viewport:{width:1000,height:760}})
    page.setDefaultTimeout(6000)
    const errors = []
    page.on('pageerror',e=>errors.push(e.message))
    page.on('request',r=>{if(/^https?:/.test(r.url())) errors.push(r.url())})
    const load = name=>page.goto(pathToFileURL(path.resolve('build/'+name+'.html')).href)
    async function shot(name) {
      await page.screenshot({path:'build/'+name+'.png',fullPage:true})
      await page.setViewportSize({width:375,height:680})
      assert(await page.evaluate(()=>document.body.scrollWidth<=innerWidth),name+' fits phone width')
      await page.setViewportSize({width:1000,height:760})
    }
    async function save(label) {
      const [download] = await Promise.all([page.waitForEvent('download'),page.getByText(label,{exact:true}).click()])
      return download.path()
    }
    await load('game')
    await shot('game')
    await page.getByText('Play now').click()
    await page.keyboard.down('ArrowRight')
    await page.waitForFunction(()=>x>450)
    await page.keyboard.up('ArrowRight')
    await page.evaluate(()=>{stars=[{x,y:410}]})
    await page.waitForFunction(()=>count===1)
    await page.evaluate(()=>{end=0})
    await page.getByText('Play again').click()
    await page.waitForFunction(()=>playing && count===0)
    await load('calendar')
    assert.equal(await page.locator('article div').count(),29)
    assert.equal(await page.locator('article div').last().textContent(),'Skating')
    const note = page.locator('article div').nth(12)
    await note.fill('Piano lesson 4pm')
    await shot('calendar')
    const calendar = await save('Download a copy')
    const copy = path.resolve('build/edited-calendar.html')
    fs.copyFileSync(calendar,copy)
    await load('edited-calendar')
    assert.equal(await note.textContent(),'Piano lesson 4pm')
    const saved=JSON.parse(await page.locator('#project').textContent())
    assert.equal(saved.kind,'calendar')
    assert.equal(saved.notes[12],'Piano lesson 4pm')
    await page.emulateMedia({media:'print'})
    assert.equal(await page.locator('nav').isVisible(),false)
    if(engine===chromium) {
      const pdf=await page.pdf({preferCSSPageSize:true})
      assert.equal((pdf.toString('latin1').match(/\/Type\s*\/Page\b/g)||[]).length,1)
    }
    await page.emulateMedia({media:'screen'})
    await load('tray')
    await shot('tray')
    await page.locator('canvas').press('ArrowRight')
    assert(await page.evaluate(()=>angle>.65))
    await page.locator('#w').fill('120')
    checkMesh(fs.readFileSync(await save('Save STL'),'utf8'))
    await load('preview')
    const button = page.frameLocator('iframe').getByRole('button')
    await button.click()
    assert.equal(await button.textContent(),'Played')
    assert.deepEqual(errors,[])
    console.log('PASS',engine.name(),'offline game, calendar edits and print, tray rotation, STL geometry and generated page')
  } finally {
    await browser.close()
  }
}
run(chromium).then(()=>run(firefox)).catch(error=>{console.error(error);process.exitCode=1})
