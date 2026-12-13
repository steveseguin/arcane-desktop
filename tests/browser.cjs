// Optional live smoke test. Install Playwright and browsers outside the runtime.
// Start the default API, load Qwen2.5 Instruct and install both speech packs.
const { chromium, firefox } = require('playwright')
const assert = require('node:assert/strict')
const http = require('node:http')

const base = 'http://127.0.0.1:8123'
async function check(engine, origin) {
  const browser = await engine.launch({ headless: true })
  try {
    const page = await browser.newPage({ acceptDownloads: true })
    const errors = []
    page.on('pageerror', error => errors.push(error.message))
    await page.goto(base)
    await page.waitForFunction(() => document.querySelector('#voice').options.length >= 4)
    const voices = await page.locator('#voice option').allTextContents()
    const piper = voices.find(name => name.startsWith('Piper'))
    assert.ok(piper)
    await page.selectOption('#voice', piper)
    const wait = word => page.waitForFunction(
      value => document.querySelector('#status').textContent.includes(value), word
    )
    await page.fill('#text', 'The blue train arrives at seven on Monday morning.')
    const download = page.waitForEvent('download')
    await page.click('#save')
    const file = await download
    assert.equal(file.suggestedFilename(), 'Arcane.wav')
    await page.click('#start')
    await page.waitForFunction(() => /Playing|Audio playback unavailable/.test(document.querySelector('#status').textContent))
    if ((await page.textContent('#status')).includes('Playing')) {
      await page.click('#stop')
      await wait('Stopped')
    } else console.log('SKIPPED audible playback. Browser output unavailable.')
    await page.click('button[data-tab=transcribe]')
    await wait('Whisper Small')
    await page.setInputFiles('#recording', await file.path())
    await page.click('#start')
    await wait('Done')
    assert.match(await page.textContent('#output'), /blue train.*monday/i)
    await page.click('button[data-tab=chat]')
    await wait('qwen2')
    await page.fill('#text', 'What is 2 + 2? Answer with one digit.')
    await page.click('#start')
    await wait('Done')
    assert.match(await page.textContent('#output'), /4/)
    await page.goto(origin)
    const result = await page.evaluate(async url => {
      const { Arcane } = await import(url + '/arcane.js')
      const api = new Arcane(url)
      const answer = await api.chat([{ role: 'user', content: 'Say hello.' }])
      let length = 0
      for await (const block of api.pcm('First sentence. Second sentence.')) {
        if (block.sampleRate !== 22050) throw Error('Unexpected sample rate')
        length += block.samples.length
      }
      return { answer, length }
    }, base)
    assert.ok(result.answer && result.length > 1000)
    assert.deepEqual(errors, [])
    console.log(engine.name(), 'PASS WAV, transcription, streamed chat and cross-origin SDK')
  } finally { await browser.close() }
}

async function run() {
  const app = http.createServer((req, res) => res.end('<html>Local app</html>'))
  await new Promise(resolve => app.listen(0, '127.0.0.1', resolve))
  try {
    for (const engine of [chromium, firefox]) await check(engine, 'http://localhost:' + app.address().port)
  } finally { app.close() }
}
run().catch(error => { console.error(error); process.exitCode = 1 })
