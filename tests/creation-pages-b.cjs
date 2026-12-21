// The runner opens both versions of each saved project in one fresh browser context.
const assert = require('node:assert/strict')
const fs = require('node:fs/promises')

module.exports = async function checkPage(page, id, revision) {
  const app = page.frameLocator('iframe')
  const text = async () => (await app.locator('body').innerText()).replace(/\s+/g, ' ').trim()
  const button = name => app.getByRole('button', {name})
  const click = name => button(name).click()

  function metric(summary, label, expected) {
    assert.match(summary, new RegExp('\\b' + label + '(?:\\s*\\([^)]*\\))?\\s*:?\\s*' + expected + '\\b', 'i'))
  }

  // Each frame update reaches the viewer asynchronously. A previous save may already show "Saved".
  async function saved() {
    const data = await app.locator('body').evaluate(() => JSON.stringify(Object.entries(localStorage)))
    await page.waitForFunction(data => {
      const project = document.documentElement.dataset.arcaneProject
      const key = 'arcane:' + project + ':' + location.pathname.slice(0, location.pathname.lastIndexOf('/') + 1)
      return (localStorage.getItem(key) || '[]') === data
    }, data)
  }

  if (id === '09-counter') {
    const score = async n => assert.equal(await app.getByText(/^-?\d+$/).innerText(), String(n), 'counter score')
    await score(revision ? 2 : 0)
    await click(/^add\b/i)
    await score(revision ? 3 : 1)
    if (revision) {
      await click(/^subtract\b/i)
      await score(2)
    }
    await click(/^reset\b/i)
    await score(0)
    if (revision) {
      await click(/^subtract\b/i)
      await score(0)
    }
    await click(/^add\b/i)
    await click(/^add\b/i)
    await score(2)
    await saved()
    await page.reload()
    return score(2)
  }

  if (id === '10-portfolio') {
    const photography = ['Forest','River']
    const design = revision ? ['Poster','Atlas'] : ['Poster']
    const all = photography.concat(design)
    async function projects(expected) {
      for (const name of all)
        assert.equal(await app.getByText(name, {exact:true}).isVisible(), expected.includes(name), name + ' in ' + expected)
    }
    await projects(all)
    await click(/^photography$/i)
    await projects(photography)
    await click(/^design$/i)
    await projects(design)
    await click(/^all$/i)
    return projects(all)
  }

  if (id === '11-cart') {
    async function cart(tea, coffee, total) {
      const summary = await text()
      for (const [name,price,count] of [['tea',4,tea],['coffee',6,coffee]])
        assert.match(summary, new RegExp('\\b' + name + '\\s*[^\\w$]*\\$' + price +
          '(?:\\.00)?\\s*[^\\w]*quantity\\s*:?\\s*' + count + '\\b', 'i'))
      const amount = summary.match(/\btotal\s*:?\s*\$\s*(\d+(?:\.\d+)?)/i)
      assert.equal(Number(amount?.[1]), total, 'cart total in ' + summary)
    }
    await cart(0, 0, 0)
    await click(/add tea/i)
    await cart(1, 0, 4)
    await click(/add tea/i)
    await click(/add coffee/i)
    await cart(2, 1, 14)
    await click(/add coffee/i)
    await click(/add coffee/i)
    await cart(2, 3, 26)
    if (revision) {
      const code = app.getByRole('textbox', {name:/discount|code/i})
      for (const [coupon,total] of [['INVALID',26],['SAVE10',23.4],['SAVE10',23.4]]) {
        await code.fill(coupon)
        await click(/^apply\b/i)
        await cart(2, 3, total)
      }
    }
    await click(/^clear\b/i)
    await cart(0, 0, 0)
    if (!revision) await saved()
    return
  }

  if (id === '12-words') {
    const input = app.getByRole('textbox')
    async function counts(value, words, lines) {
      assert.equal(await input.inputValue(), value)
      const summary = await text()
      metric(summary, 'words', words)
      metric(summary, 'characters', value.length)
      if (revision) metric(summary, 'lines', lines)
    }
    await counts('', 0, 0)
    await input.fill('apple ')
    await counts('apple ', 1, 1)
    const sample = 'red  and blue\n\norange pear'
    await input.fill(sample)
    await counts(sample, 5, 2)
    await click(/^clear\b/i)
    await counts('', 0, 0)
    if (!revision) await saved()
    return
  }

  if (id === '13-weather') {
    const weather = app.getByRole('region', {name:/weather/i})
    async function sample(city, celsius, condition) {
      await click(city)
      const shown = await weather.innerText()
      assert.match(await text(), /\bsample\b/i)
      assert.ok(shown.includes(city), 'current city ' + city)
      assert.match(shown, new RegExp('\\b' + celsius + '\\s*°?\\s*C\\b', 'i'))
      assert.match(shown, condition)
    }
    await sample('Halifax', 8, /\brainy\b/i)
    if (revision) await sample('Vancouver', 15, /\bcloudy\b/i)
    return sample('Toronto', 12, /\bsunny\b/i)
  }

  if (id === '14-recipe') {
    const servings = app.getByRole('spinbutton', {name:/servings/i})
    async function ingredients(n) {
      assert.equal(await servings.inputValue(), String(n), 'servings')
      const summary = await text()
      assert.match(summary, new RegExp('flour\\s*:?\\s*' + n*50 + '\\s*g\\b', 'i'))
      assert.match(summary, new RegExp('milk\\s*:?\\s*' + n*100 + '\\s*ml\\b', 'i'))
    }
    await ingredients(revision ? 3 : 2)
    for (const n of [1,5,3]) {
      await servings.fill(String(n))
      await ingredients(n)
    }
    if (revision) {
      await click(/^reset\b/i)
      await ingredients(2)
    } else await saved()
    return
  }

  if (id === '15-notes') {
    const note = app.locator('textarea')
    const original = 'Pack  blue paper\nBring scissors.'
    const value = revision ? original + ' Plus tape.' : original
    assert.equal(await note.inputValue(), revision ? original : '', 'saved note on opening')
    if (revision) metric(await text(), 'characters', original.length)
    await note.fill(value)
    if (revision) metric(await text(), 'characters', value.length)
    await saved()
    await page.reload()
    assert.equal(await note.inputValue(), value, 'note after reload')
    if (revision) metric(await text(), 'characters', value.length)
    await click(/download/i)
    const [file] = await Promise.all([page.waitForEvent('download'), page.locator('#download').click()])
    assert.match(file.suggestedFilename(), /\.txt$/i)
    assert.equal((await fs.readFile(await file.path(), 'utf8')).replace(/\r\n/g, '\n'), value)
    return
  }

  if (id === '16-event') {
    assert.match(await app.locator('title').textContent(), /community craft fair/i)
    assert.match(await text(), /may 2(?:nd)?,? 2027/i)
    if (revision) assert.match(await text(), /cedar hall/i)
    const name = app.getByRole('textbox', {name:/name/i})
    const size = app.getByRole('spinbutton', {name:/party/i})
    const status = app.getByRole('status')
    const guest = revision ? 'Sam Reed' : 'Avery Green'
    const count = revision ? '3' : '5'
    await name.fill(guest)
    await size.fill(count)
    await click(/rsvp|submit/i)
    const confirmation = await status.innerText()
    assert.ok(confirmation.includes(guest), 'RSVP for ' + guest)
    assert.match(confirmation, new RegExp('\\b' + count + '\\b'))
    if (revision) {
      await click(/^clear\b/i)
      assert.equal(await name.inputValue(), '')
      assert.ok(['', '1'].includes(await size.inputValue()), 'party size reset')
      assert.doesNotMatch(await status.innerText(), /Sam Reed|Avery Green|\bconfirmed\b|\b[35]\b/i)
    }
    return
  }

  assert.fail('Unknown creation case ' + id)
}
