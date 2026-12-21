// This script is embedded in each saved page. The parent owns the toolbar,
// storage namespace and downloads. Only the opaque frame runs model code.
(() => {
  'use strict'
  const byId = id => document.getElementById(id)
  const frame = document.querySelector('iframe')
  const limit = 256 * 1024
  const project = document.documentElement.dataset.arcaneProject
  const review = document.documentElement.dataset.arcaneReview === 'true'
  // Versions in one directory share a project. A copied folder starts fresh.
  const key = 'arcane:' + project + ':' + location.pathname.slice(0,location.pathname.lastIndexOf('/')+1)
  let state = '[]', generation = 0, writes = 0
  const reload = byId('reload')
  const status = byId('status')

  function report(message) {
    byId('problem').value = message.slice(0,1200)
    byId('copy').value = 'Copy error'
    byId('errors').hidden = false
    byId('errors').open = true
  }
  addEventListener('securitypolicyviolation',event => {
    if (event.effectiveDirective === 'frame-src') report('This page tried to navigate away. External pages are blocked.')
  })
  async function copy(button,box) {
    try {
      await navigator.clipboard.writeText(box.value)
      button.value = 'Copied'
    } catch {
      box.focus()
      box.select()
      button.value = 'Press Ctrl+C'
    }
  }
  byId('copy').onclick = () => copy(byId('copy'),byId('problem'))
  byId('copyFindings').onclick = () => copy(byId('copyFindings'),byId('findings'))
  function readPairs(text) {
    if (typeof text !== 'string' || text.length > limit || new TextEncoder().encode(text).length > limit)
      throw Error('Project data must fit in 256 KiB.')
    const entries = JSON.parse(text)
    if (!Array.isArray(entries) || !entries.every(pair => Array.isArray(pair) && pair.length === 2 &&
      pair.every(part => typeof part === 'string'))) throw Error('Choose a data file exported by Arcane.')
    return entries
  }
  function update(text,loading = false) {
    readPairs(text)
    state = text
    // Temporary previews can restart the iframe without ever opening the
    // browser's storage, even if a saved page has the same project ID.
    if (review) return
    try {
      if (!loading) {
        if (state === '[]') localStorage.removeItem(key)
        else localStorage.setItem(key,state)
        writes++
      }
      const label = state === '[]' ? 'No saved data' : loading ? 'Loaded saved data' : 'Saved in this browser'
      status.textContent = loading ? label : label + ' · Update ' + writes
    } catch {
      status.textContent = 'Session only · Export before closing'
    }
  }
  if (review) {
    byId('brand').textContent = 'Arcane · Temporary preview'
    status.textContent = 'Return to chat to save the app. Preview data lasts only in this tab.'
    for (const id of ['export','import','file','reset']) byId(id).remove()
  } else {
    try { update(localStorage.getItem(key) || '[]',true) }
    catch { status.textContent = 'Session only · Export before closing' }
    byId('export').onclick = () => download(new Blob([state],{type:'application/json'}),'arcane-data.json')
    byId('import').onclick = () => byId('file').click()
    byId('file').onchange = importData
    byId('reset').onclick = resetData
  }

  // A browser reload can discard queued postMessages. Ask the running frame
  // for its latest snapshot before replacing it, even in session-only mode.
  let pendingReload, request = 0
  function cancelReload() {
    clearTimeout(pendingReload)
    pendingReload = null
    reload.disabled = false
  }
  reload.onclick = () => {
    reload.disabled = true
    pendingReload = setTimeout(() => {
      cancelReload()
      report('The app did not respond. It was left open to keep your work.')
    },5000)
    frame.contentWindow.postMessage({type:'snapshot',generation,request:++request},'*')
  }

  function download(blob,name) {
    const link = document.createElement('a')
    link.download = name
    link.href = URL.createObjectURL(blob)
    link.click()
    setTimeout(() => URL.revokeObjectURL(link.href),10000)
  }
  async function importData(event) {
    const file = event.target.files[0]
    if (!file) return
    event.target.value = ''
    try {
      if (file.size > limit) throw Error('Project data must fit in 256 KiB.')
      if (state !== '[]' && !confirm('Replace this page’s saved data with the selected file?')) return
      update(await file.text())
      start()
    } catch (error) { report('Import failed. ' + error.message) }
  }
  function resetData() {
    if (!confirm('Clear this project’s browser data and restart the page?')) return
    update('[]')
    start()
  }

  // No paths, HTML, executable files or automatic downloads from the frame.
  function offer(blob) {
    if (review) return report('Return to chat and save the app before downloading files.')
    const button = byId('download')
    button.hidden = true
    button.onclick = null
    const formats = new Map([['text/plain','txt'],['text/csv','txt'],['application/json','json'],['image/png','png']])
    const type = blob instanceof Blob && blob.type.split(';')[0]
    const ext = formats.get(type)
    if (!ext || blob.size > 1024*1024) return report('Only text, JSON or PNG exports up to 1 MiB are available.')
    button.value = 'Save .' + ext + ' · ' + Math.ceil(blob.size/1024) + ' KiB'
    button.hidden = false
    button.onclick = () => {
      download(new Blob([blob],{type:ext === 'txt' ? 'text/plain' : type}),'creation.' + ext)
      button.hidden = true
      button.onclick = null
    }
  }
  addEventListener('message',event => {
    const msg = event.data
    if (event.source !== frame.contentWindow || event.origin !== 'null' || !msg || msg.generation !== generation) return
    const value = msg.value
    if (msg.type === 'download') return offer(value)
    if (typeof value !== 'string') return
    if (msg.type === 'error') report(value)
    if (msg.type === 'title') {
      frame.title = value.replace(/[\u202a-\u202e\u2066-\u2069]/g,'').trim().slice(0,100) || 'My creation'
      document.title = (review ? 'Preview · ' : '') + frame.title
    }
    if (msg.type === 'data') {
      try { update(value) } catch (error) { report(error.message) }
    }
    if (msg.type === 'snapshot' && pendingReload && msg.request === request) {
      cancelReload()
      try {
        if (state !== value) update(value)
        start()
      } catch (error) { report(error.message) }
    }
  })

  // Test traffic has a different source window from the live app. Never call
  // update, offer or report with a test message. Only relay validated string
  // pairs from the first disposable frame to the second.
  const check = byId('check'), checks = byId('checks')
  const bench = document.createElement('div')
  bench.inert = true
  bench.style.cssText = 'position:fixed;left:-200vw;top:0;pointer-events:none'
  document.body.append(bench)
  const root = bench.attachShadow({mode:'closed'})
  let probe, timeout, findings, clicks, run = 0
  function stopCheck() {
    clearTimeout(timeout)
    probe?.remove()
    probe = null
    check.disabled = false
    checks.hidden = true
  }
  function finish(summary,notes) {
    stopCheck()
    byId('result').textContent = summary
    byId('findings').value = notes
    byId('copyFindings').value = 'Copy findings'
    checks.open = !!notes
    byId('findings').hidden = byId('copyFindings').hidden = !notes
    checks.hidden = false
  }
  function tryCopy(entries,phase) {
    probe?.remove()
    probe = document.createElement('iframe')
    probe.setAttribute('sandbox',frame.getAttribute('sandbox'))
    probe.dataset.phase = phase
    probe.referrerPolicy = 'no-referrer'
    probe.width = frame.clientWidth
    probe.height = frame.clientHeight
    probe.srcdoc = pageSource(entries,++run,phase)
    root.append(probe)
  }
  function runCheck() {
    check.disabled = true
    findings = new Set()
    clicks = 0
    byId('result').textContent = 'Trying a separate copy with sample data…'
    checks.open = false
    byId('findings').hidden = byId('copyFindings').hidden = true
    checks.hidden = false
    timeout = setTimeout(()=>finish('Check timed out. Try the app manually.',''),5000)
    tryCopy([],1)
  }
  check.onclick = runCheck
  addEventListener('message',event => {
    const msg = event.data
    if (!probe || event.source !== probe.contentWindow || event.origin !== 'null' ||
        !msg || msg.type !== 'check' || msg.generation !== run) return
    if (msg.phase !== Number(probe.dataset.phase) || !Number.isInteger(msg.clicks) ||
        msg.clicks < 0 || msg.clicks > 12) return
    clicks += msg.clicks
    if (msg.spaces) findings.add('Remove extra whitespace in event names registered with addEventListener.')
    if (Number.isInteger(msg.unwired) && msg.unwired > 0 && msg.unwired <= 12)
      findings.add('Check button ' + msg.unwired + ' in page order. No click handler was detected.')
    const when = button => Number.isInteger(button) && button > 0 && button <= 12 ?
      ' while testing button ' + button : ' during the sample run'
    if (msg.failed) {
      const where = Number.isInteger(msg.line) && msg.line > 0 && msg.line <= 1000000 ? ' on line ' + msg.line : ''
      const error = ['ReferenceError','SyntaxError','TypeError','RangeError'].includes(msg.error) ? msg.error : 'A script failed'
      findings.add(error + where + when(msg.button) + '.')
    }
    if (msg.rejected) findings.add('Unhandled promise rejection' + when(msg.rejectButton) + '.')
    if (msg.phase === 1) {
      try { tryCopy(readPairs(msg.state),2) }
      catch { finish('Could not reload the sample data. Check storage manually.','') }
      return
    }
    if (msg.unread) findings.add('The app read none of its saved values at startup. Check that it reads the same localStorage keys it writes.')
    if (msg.fraction === true) findings.add('A whole-number field passed a fraction to parseInt. Try a decimal manually to check for silent truncation.')
    const coverage = clicks + ' sample clicks · ' + (msg.unread ? 'Sample data unread' : msg.stored ? 'Sample data read' : 'No data to reload')
    finish(coverage + (findings.size ? ' · Possible issues' : ' · No issues detected'),[...findings].join('\n'))
  })

  // This function runs in the child before any generated script. It receives
  // only this project's string pairs. There is no parent read or request API.
  function child(entries,generation,limit,offset,phase) {
    const send = (type,value) => {
      if (!phase) parent.postMessage({type,value,generation},'*')
    }
    if (!phase) {
      addEventListener('error',e => {
        if (e.message) send('error',(e.lineno > offset ? 'Line ' + (e.lineno-offset) + ', column ' + e.colno + '\n' : '') + e.message)
      })
      addEventListener('unhandledrejection',e => send('error','Unhandled promise rejection\n' + String(e.reason)))
      addEventListener('DOMContentLoaded',() => send('title',document.title))
    }

    let data = new Map(entries)
    addEventListener('message',event => {
      const msg = event.data
      if (event.source === parent && msg?.type === 'snapshot' && msg.generation === generation)
        parent.postMessage({type:'snapshot',generation,request:msg.request,value:JSON.stringify([...data])},'*')
    })
    function commit(next) {
      const text = JSON.stringify([...next])
      if (new TextEncoder().encode(text).length > limit)
        throw new DOMException('Project data must fit in 256 KiB.','QuotaExceededError')
      data = next
      send('data',text)
    }
    const saved = phase === 2 ? new Map(entries) : null
    let readSaved = false
    function read(key) {
      if (saved?.has(key) && saved.get(key) === data.get(key)) readSaved = true
      return data.get(key)
    }
    const api = {
      get length() { return data.size },
      key: i => [...data.keys()][i] ?? null,
      getItem: k => read(String(k)) ?? null,
      setItem: (k,v) => commit(new Map(data).set(String(k),String(v))),
      removeItem(k) { const next = new Map(data); next.delete(String(k)); commit(next) },
      clear: () => commit(new Map())
    }
    const storage = new Proxy(Object.create(null),{
      get: (_,k) => Object.hasOwn(api,k) ? api[k] : read(k),
      set: (_,k,v) => { api.setItem(k,v); return true },
      deleteProperty: (_,k) => { api.removeItem(k); return true },
      has: (_,k) => data.has(k) || Object.hasOwn(api,k),
      ownKeys: () => [...data.keys()],
      getOwnPropertyDescriptor: (_,k) => data.has(k) ? {configurable:true,enumerable:true,value:data.get(k)} : undefined
    })
    Object.defineProperty(window,'localStorage',{value:storage})

    window.alert = message => {
      const dialog = document.createElement('dialog')
      const close = document.createElement('button')
      close.textContent = 'OK'
      close.onclick = () => dialog.close()
      dialog.onclose = () => dialog.remove()
      dialog.append(String(message),document.createElement('hr'),close)
      document.documentElement.append(dialog)
      dialog.showModal()
    }
    // Script handlers still receive submit events. CSP enforces the same
    // boundary even if generated code replaces this convenience handler.
    addEventListener('submit',event => {
      if (event.target.method !== 'dialog') event.preventDefault()
    })
    HTMLFormElement.prototype.submit = function() {
      send('error','Sending forms is disabled. Use a local submit handler instead.')
    }
    const objects = new Map()
    const create = URL.createObjectURL, revoke = URL.revokeObjectURL
    URL.createObjectURL = blob => { const url = create(blob); objects.set(url,blob); return url }
    URL.revokeObjectURL = url => { objects.delete(url); revoke(url) }
    function request(link) {
      const url = link.getAttribute('href') || ''
      if (link.hasAttribute('download')) {
        let blob = objects.get(url)
        if (url.startsWith('data:') && url.length <= 4*1024*1024) {
          const comma = url.indexOf(','), header = url.slice(5,comma), body = url.slice(comma+1)
          const content = header.endsWith(';base64') ? Uint8Array.from(atob(body),c=>c.charCodeAt(0)) : decodeURIComponent(body)
          blob = new Blob([content],{type:header.split(';')[0] || 'text/plain'})
        }
        send('download',blob)
      } else if (url.startsWith('#')) {
        location.hash = url
        const target = document.getElementById(decodeURIComponent(url.slice(1)))
        if (target) target.scrollIntoView()
        else if (url === '#') scrollTo(0,0)
      } else if (url) send('error','External links are disabled in this local preview.')
    }
    addEventListener('click',event => {
      const link = event.target.closest('a[href],area[href]')
      if (link && !event.defaultPrevented) { event.preventDefault(); request(link) }
    })
    const click = HTMLAnchorElement.prototype.click
    HTMLAnchorElement.prototype.click = function() {
      if (this.isConnected) click.call(this)
      else request(this)
    }
    if (phase) test()

    function test() {
      const result = {type:'check',generation,phase,clicks:0}
      let button = 0
      function failure(line,error) {
        if (result.failed) return
        result.failed = true
        if (typeof error === 'string') result.error = error
        result.line = line - offset
        result.button = button
      }
      addEventListener('error',e => { if (e instanceof ErrorEvent) failure(e.lineno,e.error?.name) })
      addEventListener('unhandledrejection',() => {
        if (!result.rejected) result.rejectButton = button
        result.rejected = true
      })
      const handlers = new WeakSet()
      const listen = EventTarget.prototype.addEventListener
      const mouse = ['click','mousedown','mouseup','pointerdown','pointerup','touchstart','touchend']
      EventTarget.prototype.addEventListener = function(type,...args) {
        if (typeof type === 'string') {
          if (type !== type.trim() && mouse.concat('change','input','submit').includes(type.trim())) result.spaces = true
          if (mouse.includes(type)) handlers.add(this)
        }
        return listen.call(this,type,...args)
      }
      function wired(node) {
        // Delegation, native form buttons and declarative popovers are valid.
        if (node.form && node.type !== 'button' || node.hasAttribute('popovertarget') || node.hasAttribute('commandfor')) return true
        for (; node; node = node === document ? window : node.parentNode) {
          if (handlers.has(node) || mouse.some(type => node['on'+type])) return true
        }
        return false
      }
      const visible = el => el.isConnected && !el.matches(':disabled') &&
        el.getClientRects().length && getComputedStyle(el).visibility === 'visible'
      // Hook before scripts can cache either name. Only the reload copy gets
      // fractional inputs, after the storage check. Report no field values.
      const samples = new Set()
      if (phase === 2) {
        const parse = window.parseInt
        window.parseInt = Number.parseInt = function(value,radix) {
          const n = parse(value,radix)
          if (samples.has(value) && n === Math.trunc(Number(value))) result.fraction = true
          return n
        }
      }
      function tryFraction(field) {
        const step = Number(field.step || 1)
        if (!field.willValidate || field.closest('[inert]') || !Number.isInteger(step) || step <= 0 ||
            !Number.isInteger(Number(field.min || field.defaultValue || 0))) return false
        const old = field.value
        const min = field.min ? Number(field.min) : -Infinity
        const max = field.max ? Number(field.max) : Infinity
        // An uncommon fraction avoids matching unrelated literals like 1.5.
        field.value = String(Math.max(min,Math.min(1,max-1)) + 0.53179)
        const {stepMismatch,rangeUnderflow,rangeOverflow} = field.validity
        if (!stepMismatch || rangeUnderflow || rangeOverflow) {
          field.value = old
          return false
        }
        samples.add(field.value)
        samples.add(field.valueAsNumber)
        return true
      }
      const wait = ms => new Promise(resolve => setTimeout(resolve,ms))
      addEventListener('load',async () => {
        await wait(60)
        result.stored = !!saved?.size
        result.unread = result.stored && !readSaved
        const fields = document.querySelectorAll(phase === 1 ? 'input:not([type]),input[type=text],textarea' : 'input[type=number]')
        let filled = 0
        for (let i=0; i<Math.min(fields.length,phase === 1 ? 4 : 24); i++) {
          const field = fields[i]
          if (field.readOnly || !visible(field)) continue
          if (phase === 1) {
            if (field.value) continue
            field.value = 'Arcane sample'
          } else if (!tryFraction(field)) continue
          for (const type of ['input','change']) field.dispatchEvent(new Event(type,{bubbles:true}))
          if (++filled === 4) break
        }
        const buttons = [...document.querySelectorAll('button,input[type=button],input[type=submit]')].slice(0,12)
        // Reverse the order after reload to exercise controls that need a
        // non-empty list or a positive counter on the second pass.
        const order = [...buttons.keys()]
        for (const i of phase === 1 ? order : order.reverse()) {
          const el = buttons[i]
          if (!visible(el)) continue
          button = i+1
          if (!result.unwired && !wired(el)) result.unwired = button
          el.click()
          result.clicks++
          await wait(12)
        }
        // The browser reports unhandled rejections after the current task.
        await wait(160)
        if (phase === 1) result.state = JSON.stringify([...data])
        parent.postMessage(result,'*')
      },{once:true})
    }
  }
  function pageSource(entries,id,phase) {
    // Escape text even on import. A closing script tag in a stored value must
    // never become markup, in the parent or the child.
    const source = '(' + child.toString() + ')'
    const initial = JSON.stringify(entries).replaceAll('<','\\u003c')
    const line = source.split('\n').length
    return '<!doctype html><script>' + source + '(' + initial + ',' + id + ',' + limit + ',' + line + ',' + phase + ')<\/script>\n' +
      frame.dataset.arcaneSource
  }
  function start() {
    cancelReload()
    stopCheck()
    generation++
    byId('errors').hidden = byId('download').hidden = true
    byId('download').onclick = null
    frame.srcdoc = pageSource(JSON.parse(state),generation,0)
  }
  start()
  if (review) runCheck()
})()
