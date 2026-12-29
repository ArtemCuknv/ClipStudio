export const $ = id => document.getElementById(id)
export const all = (sel, node = document) => [...node.querySelectorAll(sel)]
export const clamp = (v, min, max) => Math.min(max, Math.max(min, v))
export const pad = n => String(n).padStart(2, '0')
export const wait = delay => new Promise(resolve => setTimeout(resolve, delay))
export const round = t => Math.round(t * 100) / 100

// Keep the browser's transient user activation. A file dialog started by the
// background Windows process may be hidden behind the browser.
export function chooseVideo(receive, parent = document.body, multiple = false) {
  const chooser = document.createElement('input')
  chooser.type='file'
  chooser.multiple=multiple
  chooser.accept='video/*,.mp4,.mov,.webm,.mkv,.avi,.m4v,.mpg,.mpeg,.ts,.mts,.m2ts,.flv,.wmv,.3gp,.ogv,.vob'
  chooser.hidden=true
  chooser.dataset.localPicker=''
  parent.querySelector('input[data-local-picker]')?.remove()
  parent.append(chooser)
  chooser.oncancel=()=>chooser.remove()
  chooser.onchange=()=>{
    const files=[...chooser.files]
    chooser.remove()
    if (files.length) receive(multiple?files:files[0])
  }
  chooser.click()
}

export function time(t, decimals = true) {
  const count = Math.max(0, Math.round((Number(t) || 0) * (decimals ? 100 : 1)))
  const s = decimals ? Math.floor(count / 100) : count
  const hours = s >= 3600 ? pad(Math.floor(s / 3600)) + ':' : ''
  return hours + pad(Math.floor(s / 60) % 60) + ':' + pad(s % 60) + (decimals ? '.' + pad(count % 100) : '')
}

export function seconds(value) {
  const fields = value.trim().replace(',', '.').split(':')
  if (fields.at(-1).startsWith('.')) fields[fields.length-1]='0'+fields.at(-1)
  if (fields.length > 3 || !fields.every((v,i) => (i === fields.length - 1 ? /^\d+(?:\.\d*)?$/ : /^\d+$/).test(v))) return NaN
  if (fields.slice(1).some(n => Number(n) >= 60)) return NaN
  const result = fields.reduce((a,b) => a * 60 + Number(b), 0)
  return Number.isFinite(result) ? round(result) : NaN
}

export function rangeFill(el) {
  const percent = 100 * (Number(el.value) - Number(el.min)) / (Number(el.max) - Number(el.min))
  el.style.setProperty('--fill', percent + '%')
}

export function setTime(node, value) {
  if (document.activeElement !== node) {
    node.value = time(value)
    node.classList.toggle('long', node.value.length > 8)
  }
}

export function dimensions(width, ratio, split) {
  const [x,y] = ratio.split(':').map(Number)
  const height = Math.round(width * y / x / 2) * 2
  return { width, height, boundary: Math.round(height * split / 200) * 2 }
}

export const isSolo = state => ['original','single','blur'].includes(state.layout)

export function nativeSize(media) {
  const {width:w,height:h}=media
  return w>=2 && h>=2 && w%2===0 && h%2===0 && w<=4096 && h<=8192 && w*h<=9437184
}

export function projectDimensions(app,width=app.state.width) {
  const s=app.state,source=app.media.top
  const ratio=s.layout==='original' && source ? source.width+':'+source.height : s.ratio
  const dims=dimensions(width,ratio,s.split)
  if (isSolo(s)) {
    dims.height=Math.max(2,dims.height)
    dims.boundary=dims.height
  }
  return dims
}

export function makeClips(duration, step) {
  const clips = []
  if (!Number.isFinite(step) || step < 1 || duration <= 0) return clips
  for (let start = 0; start < duration && clips.length <= 500; start += step) {
    let end = Math.min(duration, start + step)
    if (duration - end < .1) end = duration
    clips.push({ start, end, lower:[] })
    if (end === duration) break
  }
  return clips
}

export function youtubeTime(value) {
  try {
    const text = value.trim()
    const url = new URL(text.includes('://') ? text : 'https://' + text)
    const hash = new URLSearchParams(url.hash.slice(1))
    const raw = url.searchParams.get('t') || url.searchParams.get('start') || hash.get('t') || ''
    const m = /^(?:(\d+)h)?(?:(\d+)m)?(?:(\d+(?:\.\d+)?)s?)?$/i.exec(raw)
    const t = m ? Number(m[1]||0)*3600 + Number(m[2]||0)*60 + Number(m[3]||0) : seconds(raw)
    return Number.isFinite(t) && t>0 ? round(t) : 0
  } catch { return 0 }
}

export const track = (id, volume) => ({ id, volume, fit:'cover', x:.5, y:.5 })
export const defaults = () => ({
  title:'Новый проект', top:track('demo-main', 100), bottom:track('demo-balls', 0),
  ratio:'9:16', split:45, contrast:8,
  width:1080, fps:30, clips:[{start:3, end:18}], active:0
})

let toastTimer
export function toast(message, delay = 3200) {
  clearTimeout(toastTimer)
  $('toast').textContent = message
  $('toast').hidden = false
  toastTimer = setTimeout(() => $('toast').hidden = true, delay)
}

export function fileReady(video, url) {
  return new Promise((resolve, reject) => {
    const done = async (ok) => {
      clearTimeout(timer)
      video.onloadeddata = video.onerror = null
      if (!ok) return reject(new Error('Браузер не смог открыть видео.'))
      // On some GPU decoders loadeddata fires before drawImage can see the first frame.
      // A detached thumbnail decoder may never request a repaint, so keep a timeout.
      await Promise.race([wait(120),new Promise(ready => {
        if (video.requestVideoFrameCallback) video.requestVideoFrameCallback(ready)
        else requestAnimationFrame(() => requestAnimationFrame(ready))
      })])
      resolve(video)
    }
    const timer = setTimeout(() => done(false), 18000)
    video.onloadeddata = () => done(true)
    video.onerror = () => done(false)
    video.src = url
    video.load()
  })
}

export function snap(video, size = 200) {
  if (!video.videoWidth || video.readyState < 2) return null
  const scale = size / Math.max(video.videoWidth, video.videoHeight)
  const c = document.createElement('canvas')
  c.width = Math.max(1, Math.round(video.videoWidth * scale))
  c.height = Math.max(1, Math.round(video.videoHeight * scale))
  c.getContext('2d').drawImage(video, 0, 0, c.width, c.height)
  return c
}

export function paint(ctx, image, x, y, w, h, settings) {
  if (!image) return
  const width = image.videoWidth || image.width, height = image.videoHeight || image.height
  const fit = settings?.fit === 'contain'
  const scale = fit ? Math.min(w / width, h / height) : Math.max(w / width, h / height)
  const dw = width * scale, dh = height * scale
  const dx = (w - dw) * (fit ? .5 : settings?.x ?? .5), dy = (h - dh) * (fit ? .5 : settings?.y ?? .5)
  ctx.save()
  ctx.beginPath()
  ctx.rect(x, y, w, h)
  ctx.clip()
  ctx.drawImage(image, x + dx, y + dy, dw, dh)
  ctx.restore()
}

export const api = {
  key: '',
  async request(path, data, refresh=true) {
    const opts = data === undefined ? {} : {
      method:'POST', headers:{ 'Content-Type':'application/json', 'X-Clip-Key':this.key }, body:JSON.stringify(data)
    }
    let response, body
    try {
      response = await fetch('/api/' + path, opts)
      body = await response.json()
    } catch {
      throw new Error('Редактор недоступен. Запустите Start.cmd и обновите страницу.')
    }
    if (response.status===403 && data!==undefined && refresh) {
      await this.init()
      return this.request(path,data,false)
    }
    if (!response.ok) throw new Error(body?.error || 'Не удалось выполнить запрос.')
    return body
  },
  async init() {
    const session = await this.request('session')
    this.key = session.key
    return session
  },
  drop(file, progress, signal) {
    return new Promise((resolve,reject) => {
      const xhr = new XMLHttpRequest()
      xhr.open('POST','/api/drop')
      xhr.responseType = 'json'
      xhr.setRequestHeader('X-Clip-Key', this.key)
      xhr.setRequestHeader('X-File-Name', encodeURIComponent(file.name))
      xhr.upload.onprogress = e => progress(e.lengthComputable ? e.loaded * 100 / e.total : 0)
      xhr.onload = () => xhr.status === 200 ? resolve(xhr.response) : reject(new Error(xhr.response?.error || 'Не удалось добавить видео.'))
      xhr.onerror = () => reject(new Error('Не удалось скопировать видео. Попробуйте выбрать файл кнопкой в редакторе.'))
      xhr.onabort = () => resolve(null)
      signal.addEventListener('abort', () => xhr.abort(), {once:true})
      xhr.send(file)
    })
  }
}
