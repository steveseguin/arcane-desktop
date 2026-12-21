// This script is embedded in each saved page. The parent owns the toolbar,
// storage namespace and downloads. Only the opaque frame runs model code.
(() => {
  'use strict'
  const byId = id => document.getElementById(id)
  const frame = document.querySelector('iframe')
  const limit = 256 * 1024
  const project = document.documentElement.dataset.arcaneProject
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
  byId('copy').onclick = async () => {
    const box = byId('problem')
    try {
      await navigator.clipboard.writeText(box.value)
      byId('copy').value = 'Copied'
    } catch {
      box.focus()
      box.select()
      byId('copy').value = 'Press Ctrl+C'
    }
  }
  function update(text,loading = false) {
    if (typeof text !== 'string' || text.length > limit || new TextEncoder().encode(text).length > limit)
      throw Error('Project data must fit in 256 KiB.')
    const entries = JSON.parse(text)
    if (!Array.isArray(entries) || !entries.every(pair => Array.isArray(pair) && pair.length === 2 &&
      pair.every(part => typeof part === 'string'))) throw Error('Choose a data file exported by Arcane.')
    state = text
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
  try { update(localStorage.getItem(key) || '[]',true) }
  catch { status.textContent = 'Session only · Export before closing' }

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
  byId('export').onclick = () => download(new Blob([state],{type:'application/json'}),'arcane-data.json')
  byId('import').onclick = () => byId('file').click()
  byId('file').onchange = async event => {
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
  byId('reset').onclick = () => {
    if (!confirm('Clear this project’s browser data and restart the page?')) return
    update('[]')
    start()
  }

  // No paths, HTML, executable files or automatic downloads from the frame.
  function offer(blob) {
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
    if (msg.type === 'title') document.title = frame.title = value.replace(/[\u202a-\u202e\u2066-\u2069]/g,'').trim().slice(0,100) || 'My creation'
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

  // This function runs in the child before any generated script. It receives
  // only this project's string pairs. There is no parent read or request API.
  function child(entries,generation,limit,offset) {
    const send = (type,value) => parent.postMessage({type,value,generation},'*')
    addEventListener('error',e => {
      if (e.message) send('error',(e.lineno > offset ? 'Line ' + (e.lineno-offset) + ', column ' + e.colno + '\n' : '') + e.message)
    })
    addEventListener('unhandledrejection',e => send('error','Unhandled promise rejection\n' + String(e.reason)))
    addEventListener('DOMContentLoaded',() => send('title',document.title))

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
    const api = {
      get length() { return data.size },
      key: i => [...data.keys()][i] ?? null,
      getItem: k => data.get(String(k)) ?? null,
      setItem: (k,v) => commit(new Map(data).set(String(k),String(v))),
      removeItem(k) { const next = new Map(data); next.delete(String(k)); commit(next) },
      clear: () => commit(new Map())
    }
    const storage = new Proxy(Object.create(null),{
      get: (_,k) => Object.hasOwn(api,k) ? api[k] : data.get(k),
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
  }
  function start() {
    cancelReload()
    generation++
    byId('errors').hidden = byId('download').hidden = true
    byId('download').onclick = null
    // Escape text even on import. A closing script tag in a stored value must
    // never become markup, in the parent or the child.
    const source = '(' + child.toString() + ')'
    const initial = JSON.stringify(JSON.parse(state)).replaceAll('<','\\u003c')
    const line = source.split('\n').length
    frame.srcdoc = '<!doctype html><script>' + source + '(' + initial + ',' + generation + ',' + limit + ',' + line + ')<\/script>\n' +
      frame.dataset.arcaneSource
  }
  start()
})()
