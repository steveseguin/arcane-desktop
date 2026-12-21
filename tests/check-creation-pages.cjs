// Run explicitly after reviewing the pages from Smoke --creation-benchmark.
// Only the HTML viewer is loaded. Never launch standalone script files.
const { chromium, firefox } = require('playwright')
const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const { pathToFileURL } = require('node:url')
const checkA = require('./creation-pages-a.cjs')
const checkB = require('./creation-pages-b.cjs')

const root = path.resolve(process.argv[2] || '')
const read = file => JSON.parse(fs.readFileSync(file, 'utf8'))
const cases = read(path.join(root, 'cases.json')).cases.filter(c => c.format === '.html')
const results = []

// Compare everything outside the encoded source and the project identifier
// with the trusted viewer from the local build, before opening any file.
function shell(html) {
  return html.replace(/data-arcane-project="[0-9a-f]{32}"/, 'PROJECT')
    .replace(/data-arcane-source="[^"<>]*"/, 'SOURCE')
}
const trusted = shell(fs.readFileSync('build/preview.html', 'utf8'))
assert(trusted.includes('SOURCE') && trusted.includes('PROJECT'))

async function checkProject(browser, engine, id) {
  assert.match(id, /^\d{2}-[a-z]+$/)
  const context = await browser.newContext({offline:true, viewport:{width:1080,height:820}})
  try {
    const errors = []
    await context.route(/^https?:/i, route => {
      errors.push('external request blocked')
      return route.abort()
    })
    const page = await context.newPage()
    page.setDefaultTimeout(6000)
    page.on('pageerror', e => errors.push(e.message))
    for (const stage of ['first','revision']) {
      errors.length = 0
      const result = {engine,id,stage,pass:false}
      try {
        const info = read(path.join(root,id,stage+'.json'))
        assert.equal(info.status, 'saved')
        const file = path.resolve(root,id,'files',info.file.replaceAll('\\','/'))
        assert(file.startsWith(path.resolve(root,id,'files')+path.sep) && file.endsWith('.html'))
        if (shell(fs.readFileSync(file,'utf8')) !== trusted) throw Error('Unexpected page wrapper')
        await page.goto(pathToFileURL(file).href)
        await page.frameLocator('iframe').locator('body').waitFor({state:'attached'})
        await page.waitForFunction(() => document.querySelector('#status').textContent.length > 0)
        const verify = Number(id.slice(0,2)) <= 8 ? checkA : checkB
        await verify(page,id,stage === 'revision')
        if (await page.locator('#errors').isVisible()) errors.push(await page.locator('#problem').inputValue())
        if (errors.length) throw Error(errors.join(' | '))
        result.pass = true
      } catch (e) {
        result.error = String(e.message).slice(0,400)
      }
      results.push(result)
      console.log(result.pass ? 'PASS' : 'FAIL',engine,id,stage,result.error || '')
    }
  } finally { await context.close() }
}

async function main() {
  assert(cases.length > 0)
  for (const kind of [chromium,firefox]) {
    const browser = await kind.launch()
    try {
      for (const {id} of cases) await checkProject(browser,kind.name(),id)
    } finally { await browser.close() }
  }
  fs.writeFileSync(path.join(root,'browser-results.json'), JSON.stringify(results,null,2)+'\n')
  if (results.some(r=>!r.pass)) process.exitCode=1
}
main().catch(e=>{console.error(e);process.exitCode=1})
