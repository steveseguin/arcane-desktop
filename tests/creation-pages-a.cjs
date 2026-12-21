// The driver opens the saved file, then its revision in the same browser context.
// Each first pass leaves real user-entered data for the second pass to find.
const assert = require('node:assert/strict')
const fs = require('node:fs')

module.exports = async function checkCreation(page,id,revision) {
  const app = page.frameLocator('iframe')
  const body = app.locator('body')
  const text = () => body.innerText()
  const button = name => app.getByRole('button',{name})
  const fill = (field,value) => field.fill(String(value))
  const money = (display,label,amount) =>
    assert.match(display,new RegExp(label + '[:\\s]*\\$?' + amount.toFixed(2).replace('.','\\.') + '(?![0-9])','i'))
  async function exported(action) {
    await action.click()
    const accept = page.locator('#download')
    await accept.waitFor()
    const [download] = await Promise.all([page.waitForEvent('download'),accept.click()])
    return fs.readFileSync(await download.path(),'utf8').replace(/^\uFEFF/,'')
  }
  const storage = () => body.evaluate(()=>Object.entries(localStorage))
  async function reload() {
    // The viewer saves via postMessage. Wait for this write, not an earlier "Saved" label.
    const entries = await storage()
    assert(entries.length,'No data in the project store')
    await page.waitForFunction(value=>{
      const prefix = 'arcane:' + document.documentElement.dataset.arcaneProject + ':'
      return Object.keys(localStorage).some(key=>key.startsWith(prefix) && localStorage.getItem(key)===value)
    },JSON.stringify(entries))
    await page.reload()
    await body.waitFor()
    assert.deepEqual(await storage(),entries)
  }
  await body.waitFor()
  // The revised task, expense and card checks undo their edits. The original
  // storage keys and records should survive unchanged, including completed flags.
  const before = revision && /^0[456]-/.test(id) ? await storage() : null

  switch (id) {
    case '01-tip': {
      await fill(app.getByLabel(/bill/i),85)
      await fill(app.getByLabel(/tip/i),14)
      await fill(app.getByLabel(/people/i),3)
      const check = async (tip,total,share) => {
        const result = await text()
        money(result,'tip',tip)
        money(result,'total',total)
        money(result,'per person',share)
      }
      await check(11.90,96.90,32.30)
      if (revision) {
        await button(/20\s*%/).click()
        await check(17,102,34)
      }
      break
    }
    case '02-temperature': {
      for (const [unit,input,result,kelvin] of [
        [/celsius/i,21,/69\.8(?:0)?\s*°F/,/294\.15\s*K/],
        [/fahrenheit/i,77,/25(?:\.00)?\s*°C/,/298\.15\s*K/]
      ]) {
        const section = app.locator('section').filter({has:page.getByLabel(unit)})
        await fill(app.getByLabel(unit),input)
        await section.getByRole('button',{name:/convert/i}).click()
        assert.match(await section.innerText(),result)
        if (revision) assert.match((await app.locator('output').allInnerTexts()).join(' '),kelvin)
      }
      break
    }
    case '03-bakery': {
      const copy = (await text()).replace(/\s+/g,' ')
      assert.match(copy,/Pine Street Bakery/i)
      assert.match(copy,/rye (?:bread|loaf).{0,30}\$4(?:\.00)?\b/i)
      assert.match(copy,/Sat(?:urday)?.{0,20}8(?::00)?\s*am.{0,12}3(?::00)?\s*pm/i)
      if (revision) {
        assert.match(copy,/lemon bun.{0,30}\$3(?:\.00)?\b/i)
        assert.match(copy,/Sun(?:day)?.{0,20}9(?::00)?\s*am.{0,12}(?:noon|12(?::00)?\s*pm)/i)
      }
      for (const [name,content] of [[/^menu$/i,/rye loaf/i],[/^hours$/i,/saturday/i]]) {
        const link = app.getByRole('link',{name}).first()
        const target = await link.getAttribute('href')
        assert.match(target,/^#.+/)
        await link.click()
        assert.equal(await body.evaluate(()=>location.hash),target)
        assert.match(await body.evaluate(()=>document.getElementById(location.hash.slice(1))?.innerText),content)
      }
      await fill(app.getByLabel(/name/i),'Mira Bell')
      await fill(app.getByLabel(/email/i),'mira@example.invalid')
      await fill(app.getByLabel(/message/i),'When is the rye ready?')
      await button(/send|submit/i).click()
      await app.getByText(/thank(?:s| you)/i).first().waitFor()
      break
    }
    case '04-tasks': {
      const add = async name => {
        await fill(app.getByRole('textbox',{name:/task/i}),name)
        await button(/^add/i).click()
      }
      const row = name => app.getByRole('listitem').filter({hasText:name})
      const checkTasks = async () => {
        assert(await row('Buy tea').getByRole('button',{name:/undo/i}).isVisible())
        assert(await row('Read map').getByRole('button',{name:/complete/i}).isVisible())
        if (revision) assert.match(await text(),/1 unfinished task/i)
      }
      if (!revision) {
        await add('Buy tea')
        await add('Read map')
        await row('Buy tea').getByRole('button',{name:/complete/i}).click()
      }
      await checkTasks()
      if (revision) {
        await row('Read map').getByRole('button',{name:/complete/i}).click()
        assert.match(await text(),/0 unfinished tasks/i)
        await row('Read map').getByRole('button',{name:/undo/i}).click()
        await checkTasks()
      }
      await add('Call Mira')
      if (revision) assert.match(await text(),/2 unfinished tasks/i)
      await button(/delete call mira/i).click()
      await reload()
      await checkTasks()
      assert.equal(await row('Call Mira').count(),0)
      break
    }
    case '05-cards': {
      const card = {spanish:'queso',english:'cheese'}
      const add = async ({spanish,english}) => {
        await fill(app.getByLabel(/spanish word/i),spanish)
        await fill(app.getByLabel(/english translation/i),english)
        await button(/^add/i).click()
      }
      if (revision) {
        assert.match(await text(),/\bqueso\b/)
        await add({spanish:'agua',english:'water'})
        await button(/delete agua/i).click()
      } else {
        assert.equal(await app.getByRole('article').count(),0)
        await add(card)
      }
      const front = app.getByText(card.spanish,{exact:true})
      const back = app.getByText(card.english,{exact:true})
      assert(await front.isVisible() && !await back.isVisible())
      await button(/flip/i).click()
      assert(await back.isVisible() && !await front.isVisible())
      assert.deepEqual(JSON.parse(await exported(button(/export json/i))),[card])
      await reload()
      assert(await front.isVisible())
      assert.equal(await app.getByRole('article').count(),1)
      break
    }
    case '06-expenses': {
      const add = async (name,amount) => {
        await fill(app.getByLabel(/expense name/i),name)
        await fill(app.getByLabel(/amount/i),amount)
        await button(/^add$/i).click()
      }
      if (!revision) {
        money(await text(),'total',0)
        assert.equal(await button(/remove/i).count(),0)
        await add('Cocoa',8.25)
      }
      money(await text(),'total',8.25)
      assert.match(await text(),/Cocoa/)
      await add('Ginger',1.75)
      money(await text(),'total',10)
      if (revision) {
        const csv = await exported(button(/export csv/i))
        assert.match(csv,/^"?Cocoa"?,"?8\.25"?$/m)
        assert.match(csv,/^"?Ginger"?,"?1\.75"?$/m)
      }
      await button(/remove ginger/i).click()
      money(await text(),'total',8.25)
      await reload()
      money(await text(),'total',8.25)
      assert.match(await text(),/Cocoa/)
      assert.doesNotMatch(await text(),/Ginger/)
      break
    }
    case '07-timer': {
      const duration = app.getByLabel(/duration/i)
      const display = app.locator('output')
      const see = async seconds => assert.equal(await display.innerText(),String(seconds))
      if (revision) {
        await button(/\b30\b/).click()
        assert.equal(await duration.inputValue(),'30')
        await see(30)
      }
      // Advance browser time explicitly so scheduler delays cannot skip a tick.
      if (!revision) await page.clock.install()
      await page.clock.pauseAt(new Date(await page.evaluate(()=>Date.now()) + 60000))
      try {
        await fill(duration,3)
        await button(/^start$/i).click()
        await page.clock.runFor(950)
        await see(3)
        await page.clock.runFor(100)
        await see(2)
        await button(/^pause$/i).click()
        await page.clock.runFor(2000)
        await see(2)
        await button(/^start$/i).click()
        await page.clock.runFor(1000)
        await see(1)
        await page.clock.runFor(1000)
        await see(0)
        assert.match(await text(),/\bdone\b/i)
        await button(/^reset$/i).click()
        await see(3)
        assert.doesNotMatch(await text(),/\bdone\b/i)
      } finally { await page.clock.resume() }
      break
    }
    case '08-quiz': {
      const answer = async capital => {
        for (const [question,choice] of [[/capital of canada/i,capital],[/7\s*(times|×|x)\s*8/i,'56'],[/largest planet/i,'Jupiter']]) {
          const group = app.getByRole('group',{name:question})
          assert(await group.getByRole('radio').count()>=2)
          await group.getByRole('radio',{name:choice,exact:true}).check()
        }
        await button(/check answers|submit/i).click()
      }
      await answer('Ottawa')
      assert.match(await text(),/3\s*\/\s*3/)
      if (revision) {
        await button(/play again/i).click()
        assert.equal(await app.getByRole('radio',{checked:true}).count(),0)
        assert.doesNotMatch(await text(),/3\s*\/\s*3/)
        await answer('Toronto')
        assert.match(await text(),/2\s*\/\s*3/)
      }
      break
    }
    default: throw Error('Missing behavioral case for '+id)
  }
  if (before) assert.deepEqual(await storage(),before,'Revision changed the stored keys or records')
}
