// Run after build.ps1 -Test with Playwright available to Node.
const {chromium, firefox} = require('playwright')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const os = require('node:os')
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

// Exercise the actual viewer emitted by Desktop with a small offline test app.
async function checkPreview(page) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(),'arcane-preview-'))
  const shell = fs.readFileSync('build/preview.html','utf8')
  const html = [
    '<html><title>Score &amp; notes</title><body><output id=score></output>',
    '<form action="https://example.invalid/submit" onsubmit="localStorage.score=+score.textContent+1;draw()"><button>Score</button></form>',
    '<a href="#end">Jump</a><div id=end></div>',
    '<button onclick="alert(\'Local message\')">Message</button>',
    '<button onclick="save()">Save</button>',
    '<button onclick="throw new Error(\'Counter failed\')">Break</button>',
    '<script>',
    'function draw(){document.querySelector("#score").textContent=localStorage.getItem("score")||"0"} draw()',
    'addEventListener("error",event=>event.preventDefault())',
    'function save(){const a=document.createElement("a");a.href=URL.createObjectURL(new Blob(["Example"],{type:"text/plain"}));',
    'a.download="not-an-executable.exe";a.click();URL.revokeObjectURL(a.href)}',
    '</script></body></html>'
  ].join('\n')
  const encoded = html.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;')
  const viewer = shell.replace(/data-arcane-source="[^"]*"/,()=> 'data-arcane-source="' + encoded + '"')
  const child = page.frameLocator('iframe')
  const score = n => child.getByText(String(n),{exact:true}).waitFor()
  async function visit(name) {
    const file = path.join(dir,name+'.html')
    fs.writeFileSync(file,viewer)
    await page.goto(pathToFileURL(file).href)
    await page.waitForFunction(()=>document.title==='Score & notes')
  }
  async function download(id) {
    const [file] = await Promise.all([page.waitForEvent('download'),page.locator(id).click()])
    return file
  }
  try {
    await visit('first')
    await score(0)
    const frame = page.frames()[1]
    assert(await frame.evaluate(()=>{
      try { void parent.document; return false } catch { return origin==='null' }
    }))
    await child.getByText('Score',{exact:true}).click()
    await score(1)
    await page.getByText('Saved in this browser · Update 1').waitFor()
    const tricky = '</script><script>window.unwanted=true</script>'
    await frame.evaluate(text=>localStorage.setItem('__proto__',text),tricky)
    await page.getByText('Saved in this browser · Update 2').waitFor()
    await page.reload()
    await score(1)
    await page.getByText('Loaded saved data').waitFor()
    assert.equal(await page.frames()[1].evaluate(()=>!window.unwanted && localStorage.getItem('__proto__')),tricky)
    await visit('second')
    await score(1)
    const backup = await (await download('#export')).path()
    fs.mkdirSync(path.join(dir,'copy'))
    await visit('copy/first')
    await score(0)
    await page.locator('#file').setInputFiles(backup)
    await score(1)
    // Simulate a reload overtaking the frame's write messages. The toolbar
    // must request the latest state, even when an older save is on disk.
    await page.evaluate(()=>addEventListener('message',event=>{
      if (event.data?.type==='data') event.stopImmediatePropagation()
    },true))
    await page.frames()[1].evaluate(()=>{
      document.body.dataset.old='true'
      localStorage.score='2'
      localStorage.score='3'
    })
    await page.locator('#reload').click()
    await score(3)
    assert.equal(await child.locator('body').getAttribute('data-old'),null)
    await page.reload()
    await score(3)
    assert.equal(await page.frames()[1].evaluate(()=>{
      try { localStorage.setItem('over','x'.repeat(262144)) } catch(error) { return error.name }
    }),'QuotaExceededError')
    await child.getByText('Jump').click()
    assert.equal(await page.frames()[1].evaluate(()=>location.hash),'#end')
    await child.getByText('Message').click()
    await child.getByRole('dialog').getByText('OK').click()
    await child.getByText('Save',{exact:true}).click()
    const saved = await download('#download')
    assert.equal(saved.suggestedFilename(),'creation.txt')
    assert.equal(fs.readFileSync(await saved.path(),'utf8'),'Example')
    await page.frames()[1].evaluate(()=>{
      const link = document.createElement('a')
      link.href = 'data:text/html,test'
      link.download = 'unsafe.html'
      link.click()
    })
    await page.waitForFunction(()=>document.querySelector('#problem').value.includes('1 MiB'))
    assert.equal(await page.locator('#download').isVisible(),false)
    await child.getByText('Break').click()
    await page.waitForFunction(()=>document.querySelector('#problem').value.includes('Counter failed'))
    await page.evaluate(()=>Object.defineProperty(navigator,'clipboard',{value:{writeText: text=>window.testCopy=text}}))
    await page.locator('#copy').click()
    assert.equal(await page.evaluate(()=>window.testCopy),await page.locator('#problem').inputValue())
    page.once('dialog',dialog=>dialog.accept())
    await page.locator('#reset').click()
    await score(0)
    await visit('first')
    await score(1)
    await page.addInitScript(()=>{
      if (window===top) Object.defineProperty(window,'localStorage',{get(){throw Error('Disabled for test')}})
    })
    await visit('private')
    await child.getByText('Score',{exact:true}).click()
    await score(1)
    await page.getByText(/Session only/).waitFor()
    await page.frames()[1].evaluate(()=>document.querySelector('#score').textContent='999')
    await page.locator('#reload').click()
    await score(1)
    await page.getByText(/Session only/).waitFor()
    assert.deepEqual(JSON.parse(fs.readFileSync(await (await download('#export')).path(),'utf8')),[['score','1']])
  } finally { fs.rmSync(dir,{recursive:true,force:true}) }
}

async function run(engine) {
  const browser = await engine.launch()
  try {
    const page = await browser.newPage({viewport:{width:1000,height:760}})
    page.setDefaultTimeout(6000)
    const errors = []
    await page.context().route(/^https?:/,route=>route.abort())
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
    await checkPreview(page)
    assert.deepEqual(errors,[])
    console.log('PASS',engine.name(),'offline game, calendar edits and print, tray rotation, STL geometry and generated page')
  } finally {
    await browser.close()
  }
}
run(chromium).then(()=>run(firefox)).catch(error=>{console.error(error);process.exitCode=1})
