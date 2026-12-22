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
  const child = page.frameLocator('iframe')
  const score = n => child.getByText(String(n),{exact:true}).waitFor()
  async function visit(name,source=html,review=false) {
    const encoded = source.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;')
    // Deliberately reuse the saved page's project ID to test isolation.
    const template = review ? shell.replace(/(<html data-arcane-project="[a-f0-9]{32}")>/,'$1 data-arcane-review="true">') : shell
    const viewer = template.replace(/data-arcane-source="[^"]*"/,()=> 'data-arcane-source="' + encoded + '"')
    const file = path.join(dir,name+'.html')
    fs.writeFileSync(file,viewer)
    await page.goto(pathToFileURL(file).href)
    await page.waitForFunction(title=>document.title===title,(review ? 'Preview · ' : '') + 'Score & notes')
  }
  async function download(id) {
    const [file] = await Promise.all([page.waitForEvent('download'),page.locator(id).click()])
    return file
  }
  async function checkApp() {
    await page.locator('#check').click()
    return checkResult()
  }
  async function checkResult() {
    await page.waitForFunction(()=>!document.getElementById('checks').hidden && !document.getElementById('check').disabled)
    const summary = await page.locator('#result').textContent()
    assert.match(summary,/sample clicks/)
    assert.equal(page.frames().length,2)
    return [summary,await page.locator('#findings').inputValue()]
  }
  try {
    await visit('first')
    await score(0)
    assert.equal(await page.locator('#checks').isVisible(),false)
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
    const [clicks,issue] = await checkApp()
    assert.match(clicks,/8 sample clicks .* Sample data read/)
    // Firefox omits the line number for inline onclick handlers.
    assert.match(issue,/script failed( on line 6)? while testing button 4/)
    assert(!issue.includes('Counter failed'))
    await score(1)
    assert.equal(await page.locator('#errors').isVisible(),false)
    assert.equal(await page.locator('#download').isVisible(),false)
    assert.equal(await page.locator('#status').textContent(),'Loaded saved data')
    assert.equal(await page.title(),'Score & notes')
    await page.evaluate(()=>Object.defineProperty(navigator,'clipboard',{value:{writeText: text=>window.testCopy=text}}))
    await page.locator('#copyFindings').click()
    assert.equal(await page.evaluate(()=>window.testCopy),issue)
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
    // Check a broken page in the same project as a working one. Only the
    // visible app should see the existing score and the unsaved text.
    await visit('broken',[
      '<html><title>Score &amp; notes</title><input><button>Remove</button><button>Add</button><button>Cart</button>',
      '<script>',
      'addEventListener("error",e=>e.preventDefault())',
      'const [remove,add,cart]=document.querySelectorAll("button")',
      'const box=document.querySelector("input")',
      'if(localStorage.score==="1" && !localStorage.name)throw Error("live only")',
      'box.oninput=e=>localStorage.name=e.target.value',
      'let n=0',
      'remove.onclick=()=>{if(n>0)missingCounter--}',
      'add.onclick=()=>{localStorage.score=++n}',
      'cart.addEventListener(" click",()=>n+=5)',
      '</script></html>'
    ].join('\n'))
    await page.waitForFunction(()=>document.querySelector('#problem').value.includes('live only'))
    await page.frames()[1].evaluate(()=>document.querySelector('input').value='unsaved')
    const [summary,notes] = await checkApp()
    assert.match(summary,/6 sample clicks/)
    assert.match(notes,/extra whitespace/)
    assert.match(notes,/button 3 in page order/)
    assert.match(notes,/ReferenceError on line 9 while testing button 1/)
    assert(!notes.includes('live only'))
    await page.setViewportSize({width:375,height:680})
    assert(await page.evaluate(()=>document.body.scrollWidth<=innerWidth),'check and page error fit phone width')
    await page.setViewportSize({width:1000,height:760})
    assert.equal(await child.locator('input').inputValue(),'unsaved')
    assert.match(await page.locator('#problem').inputValue(),/live only/)
    assert.equal(await page.frames()[1].evaluate(()=>localStorage.name),undefined)
    assert.equal(await page.frames()[1].evaluate(()=>localStorage.score),'1')
    await visit('mismatch','<html><title>Score &amp; notes</title><input><script>'+
      'const box=document.querySelector("input");Object.keys(localStorage);box.value=localStorage.oldName||"";'+
      'box.oninput=()=>localStorage.newName=box.value</script></html>')
    const [storage,warning]=await checkApp()
    assert.match(storage,/Sample data unread/)
    assert.match(warning,/same localStorage keys/)
    assert.equal(await child.locator('input').inputValue(),'')
    const numberPage = (fields,script) => '<html><title>Score &amp; notes</title>' + fields + '<script>' + script + '</script></html>'
    await visit('fraction',numberPage('<input type=number value=17><button>Set</button>',
      'const field=document.querySelector("input");document.querySelector("button").onclick=()=>localStorage.goal=parseInt(field.value,10)'))
    const [numeric,fraction] = await checkApp()
    assert.match(numeric,/Possible issues/)
    assert.match(fraction,/fraction to parseInt.*check for silent truncation/)
    assert.equal(await child.locator('input').inputValue(),'17')
    assert.equal(await page.frames()[1].evaluate(()=>localStorage.goal),undefined)
    await visit('bounded',numberPage('<input type=number min=40 max=41 step=1>',
      'const parse=Number.parseInt;document.querySelector("input").onchange=e=>parse(e.target.value,10)'))
    assert.match((await checkApp())[1],/fraction to parseInt/)
    await visit('guarded',numberPage('<input type=number step=any><input type=number step=0.5>'+
      '<input type=number readonly><input type=number hidden><input type=number min=4 max=4>'+
      '<input type=number id=guarded><button>Set</button>',
      'document.querySelector("button").onclick=()=>{parseInt("1.5");for(const f of document.querySelectorAll("input"))'+
      'if(f.id!=="guarded" || f.checkValidity()) Number.parseInt(f.value,10)}'))
    assert.equal((await checkApp())[1],'')
    await visit('working','<html><title>Score &amp; notes</title><button>Go</button><script>'+
      'const value=localStorage.getItem("name");'+
      'document.addEventListener("click",()=>localStorage.name="</scr"+"ipt><script>throw Error(123)</scr"+"ipt>")'+
      '</script></html>')
    const [healthy,empty]=await checkApp()
    assert.match(healthy,/2 sample clicks .* Sample data read .* No issues detected/)
    assert.equal(empty,'')
    assert.equal(await page.locator('#copyFindings').isVisible(),false)
    assert.equal(await page.frames()[1].evaluate(()=>localStorage.name),undefined)
    await page.evaluate(()=>{document.querySelector('#check').click();document.querySelector('#reload').click()})
    await page.waitForFunction(()=>!document.querySelector('#reload').disabled && !document.querySelector('#check').disabled)
    assert.equal(await page.locator('#checks').isVisible(),false)
    assert.equal(page.frames().length,2)
    // Opening a temporary preview automatically checks a disposable copy.
    // A toolbar restart keeps this tab's edits. Reopening starts from zero.
    await visit('review','<html><title>Score &amp; notes</title><output></output><button>Score</button><script>'+
      'const output=document.querySelector("output");output.textContent=localStorage.score||"0";'+
      'document.querySelector("button").onclick=()=>localStorage.score=++output.textContent'+
      '</script></html>',true)
    const [automatic,noIssues] = await checkResult()
    assert.match(automatic,/2 sample clicks .* Sample data read .* No issues detected/)
    assert.equal(noIssues,'')
    await score(0)
    await page.getByText(/Temporary preview/).waitFor()
    await page.getByText(/Return to chat to save the app/).waitFor()
    assert.equal(await page.locator('#import,#file,#reset,#export').count(),0)
    await child.getByText('Score',{exact:true}).click()
    await child.getByText('Score',{exact:true}).click()
    await score(2)
    await page.frames()[1].evaluate(()=>document.querySelector('output').textContent='999')
    await page.locator('#reload').click()
    await score(2)
    await page.reload()
    await checkResult()
    await score(0)
    await visit('first')
    await score(1)
    // An invalid script and a rejected promise should both yield fixed
    // diagnostics. Keep raw exception contents out of the copyable findings.
    await page.addInitScript(()=>{
      if (window===top && location.pathname.endsWith('/review-errors.html'))
        Object.defineProperty(window,'localStorage',{get(){window.touchedStorage=true;throw Error('Unexpected storage access')}})
    })
    await visit('review-errors',[
      '<html><title>Score &amp; notes</title><button>Try</button><script>',
      'addEventListener("error",e=>e.preventDefault())',
      'addEventListener("unhandledrejection",e=>e.preventDefault())',
      'localStorage.a="temporary"',
      'document.querySelector("button").onclick=()=>Promise.reject(new Error("private message"))',
      '</script><script>const invalid = ;</script></html>'
    ].join('\n'),true)
    const [failure,report] = await checkResult()
    assert.match(failure,/2 sample clicks .* Possible issues/)
    assert.match(report,/(SyntaxError|A script failed)( on line \d+)? during the sample run/)
    assert.match(report,/Unhandled promise rejection while testing button 1/)
    assert(!report.includes('private message'))
    assert.equal(await page.evaluate(()=>window.touchedStorage),undefined)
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
    // Saved by the project UI tests. Exercise all versions in one
    // browser profile so an accidental old storage key changes the answer.
    const units = page.frameLocator('iframe').locator('#units')
    async function project(version, expected, increment=false) {
      await load('project-'+version)
      assert.equal(await units.textContent(),String(expected),version)
      if (!increment) return
      await units.click()
      await page.waitForFunction(value=>{
        const prefix='arcane:'+document.documentElement.dataset.arcaneProject+':'
        return Object.keys(localStorage).some(k=>k.startsWith(prefix) && new Map(JSON.parse(localStorage[k])).get('count')===value)
      },String(expected+1))
    }
    await project('first',112,true)
    await project('revised',193,true)
    await project('layout',194)
    await project('shared',194)
    await project('copy',113)
    await project('first',113)
    await checkPreview(page)
    assert.deepEqual(errors,[])
    console.log('PASS',engine.name(),'offline game, calendar edits and print, tray rotation, STL geometry, generated page and project storage across revisions')
  } finally {
    await browser.close()
  }
}
run(chromium).then(()=>run(firefox)).catch(error=>{console.error(error);process.exitCode=1})
