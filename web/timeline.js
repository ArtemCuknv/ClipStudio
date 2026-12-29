import { $, clamp, round, time, paint, rangeFill, snap, fileReady } from './core.js'
import { atPause } from './placement.js'
import { locate } from './queue.js'
import { endOf } from './lower.js'

// A separate, muted decoder samples just the visible area. Scrubbing never
// seeks the playback element to generate thumbnails.
class Sampler {
  constructor(redraw) {
    this.redraw = redraw
    this.cache = new Map()
    this.queue = []
  }
  async set(media,first,items=null) {
    if (this.video) {
      this.video.removeAttribute('src')
      this.video.load()
    }
    const version = this.version = Symbol()
    this.items=items?.length>1 ? items : null
    this.media = this.items ? {...media,duration:this.items.at(-1).end} : media
    this.video = null
    this.cache.clear()
    this.queue = []
    this.busy = false
    this.first = first
    this.ready = false
    if (!media) return
    const video = this.video = document.createElement('video')
    video.muted = true
    video.preload = 'metadata'
    video.playsInline = true
    try { await fileReady(video,media.url) } catch { return }
    if (version !== this.version) return
    this.ready = true
    this.pump()
  }
  get(t, frames, item=null) {
    let key = Math.floor(clamp(t,0,this.media.duration-.003) * 30 + .00001)
    if (item) key=clamp(key,Math.ceil(item.start*30-.00001),Math.ceil(item.end*30-.00001)-1)
    // Keep a stable set smaller than the cache. Hundreds of tiny cuts must
    // not constantly evict and re-request each other's thumbnails.
    if (frames.size<160) frames.add(key)
    if (this.cache.has(key)) return this.cache.get(key)
    let best = item && item.index>0?null:this.first, distance = Infinity
    for (const [k,image] of this.cache) {
      if (item && (k/30<item.start-.000001 || k/30>=item.end-.000001)) continue
      if (Math.abs(k-key) < distance) {best=image; distance=Math.abs(k-key)}
    }
    return best
  }
  request(frames) {
    this.queue = [...frames].filter(k=>!this.cache.has(k))
    if (this.items) this.queue.sort((a,b)=>a-b)
    this.pump()
  }
  async pump() {
    if (!this.ready || this.busy) return
    this.busy = true
    const video = this.video, version = this.version
    while (this.queue.length > 0) {
      const k = this.queue.shift()
      if (this.cache.has(k)) continue
      let t = k/30
      if (this.items) {
        const {item,local}=locate(this.items,t)
        t=Math.min(item.duration-.003,local)
        if (video.getAttribute('src')!==item.url) {
          try {await fileReady(video,item.url)} catch {if (version===this.version) this.ready=false;break}
          if (version!==this.version) return
        }
      }
      if (Math.abs(video.currentTime - t) > .001 || video.readyState < 2) {
        const ok = await new Promise(resolve => {
          const finish = result => {
            clearTimeout(timer)
            video.onseeked = video.onerror = null
            resolve(result)
          }
          const timer = setTimeout(()=>finish(false),4500)
          video.onseeked = () => finish(true)
          video.onerror = () => finish(false)
          video.currentTime = t
        })
        if (version !== this.version) return
        if (!ok) {this.ready = false; break}
      }
      const image = snap(video,170)
      if (!image) break
      this.cache.set(k,image)
      if (this.cache.size > 175) this.cache.delete(this.cache.keys().next().value)
      this.redraw()
    }
    this.busy = false
  }
}

function context(el) {
  const scale = Math.min(2,window.devicePixelRatio || 1)
  const w = Math.round(el.clientWidth*scale), h = Math.round(el.clientHeight*scale)
  if (el.width !== w || el.height !== h) { el.width = w; el.height = h }
  const ctx = el.getContext('2d')
  ctx.setTransform(scale,0,0,scale,0,0)
  ctx.clearRect(0,0,el.clientWidth,el.clientHeight)
  return ctx
}

export class Timeline {
  constructor(app) {
    this.app = app
    this.lanes = $('lanes')
    this.start = 0
    this.span = 1
    this.top = new Sampler(() => this.drawStrips())
    this.bottom = new Sampler(() => this.drawStrips())
    this.observer = new ResizeObserver(() => this.draw())
    this.observer.observe(this.lanes)
    this.bind()
  }
  get width() { return this.lanes.clientWidth }
  get clip() { return this.app.clip }
  get duration() { return this.app.duration }
  get minSpan() { return Math.min(this.duration,1) }
  get zoomMax() { return this.duration / this.minSpan }
  get atZoom() { return this.duration > 0 && this.span < this.duration - .001 }
  position(t) { return (t-this.start)*this.width/this.span }
  at(clientX) { return clamp((clientX - this.lanes.getBoundingClientRect().left)/this.width,0,1) }
  view(left,length) {
    this.span = this.duration ? clamp(length,this.minSpan,this.duration) : 1
    this.start = clamp(left,0,Math.max(0,this.duration - this.span))
    const z = $('zoom')
    z.value = this.zoomMax > 1 ? 1000*Math.log(this.duration/this.span)/Math.log(this.zoomMax) : 0
    rangeFill(z)
    this.draw()
  }
  reset() {
    if (this.clip && this.clip.end-this.clip.start < this.duration*.35) this.fit()
    else this.view(0,this.duration)
  }
  fit() {
    if (!this.clip) return
    const range = this.clip.end - this.clip.start
    const span = Math.max(this.minSpan,range*1.35)
    this.view(this.clip.start-(span-range)/2,span)
  }
  ensure(t) {
    if (t < this.start || t > this.start+this.span) this.view(t-this.span/2,this.span)
  }
  zoom(factor, at) {
    if (!this.duration) return
    const n = clamp(this.span*factor,this.minSpan,this.duration)
    const anchor = at ?? clamp((this.app.player.pos-this.start)/this.span,.05,.95)
    this.view(this.start+anchor*(this.span-n),n)
  }
  draw() {
    if (!this.width) return
    this.selection()
    this.cursor(this.app.player.pos)
    this.drawStrips()
    this.drawRuler()
    $('overview').hidden = !this.atZoom
    if (this.atZoom) {
      const w = $('overview').clientWidth
      const thumb = Math.max(19,this.span/this.duration*w)
      $('viewport').style.width = thumb+'px'
      $('viewport').style.left = (w-thumb)*this.start/(this.duration-this.span)+'px'
    }
  }
  drawRuler() {
    const el = $('ruler'), ctx = context(el)
    if (!this.duration) return
    const minStep = this.span/this.width * (this.duration >= 3600 ? 108 : 82)
    const step = [.1,.2,.25,.5,1,2,3,5,10,15,20,30,45,60,120,180,300,600,900,1200,1800,3600,7200,14400,28800,86400].find(v=>v>=minStep) || minStep
    ctx.font = '11px "Segoe UI Variable Text","Segoe UI",sans-serif'
    ctx.textBaseline = 'middle'
    const divisions = step === .25 ? 5 : 6
    const unit = step/divisions
    const first = Math.ceil(this.start/unit-.0001)
    const last = Math.floor((this.start+this.span)/unit+.0001)
    for (let i=first;i<=last;i++) {
      const t = i*unit, x = this.position(t), tick = i%divisions === 0
      if (tick) {
        const value = time(t,step<1)
        const size = ctx.measureText(value).width
        const dx = clamp(x - size/2, 0, this.width-size)
        ctx.fillStyle = '#aaaab7'
        ctx.fillText(value,dx,el.clientHeight/2-3)
      } else {
        const h = i%3===0 ? 7 : 4
        ctx.fillStyle = '#575763'
        ctx.fillRect(Math.floor(x),el.clientHeight/2-h/2-3,1,h)
      }
    }
  }
  drawStrips() {
    if (this.drawPending) return
    this.drawPending = requestAnimationFrame(() => {
      this.drawPending = 0
      for (const key of ['top','bottom']) {
        const sampler = this[key], top = key==='top'
        if (!top && !this.app.lower.enabled) continue
        const el = $(top?'stripTop':'stripBottom'), ctx = context(el)
        if (!this.clip || !sampler.media || !this.width) continue
        const h = el.clientHeight, frames = new Set()
        if (!top) {
          const lower=this.app.lower
          for (const p of lower.pieces) {
            const m=lower.source(p)
            if (!m) continue
            const x=lower.x(p.at),end=lower.x(endOf(p))
            const from=Math.max(0,x),to=Math.min(this.width,end)
            if (to<=from) continue
            const n=Math.ceil((to-from)/(h*1.24)), step=(to-from)/n
            for (let i=0;i<n;i++) {
              const center=from+(i+.5)*step
              const t=m.start+p.offset+(center-x)/(end-x)*p.duration
              const image=sampler.get(t,frames,m)
              const left=Math.round(from+i*step)
              paint(ctx,image,left,0,Math.round(from+(i+1)*step)-left,h)
            }
          }
          if (!lower.drag && !this.drag) sampler.request(frames)
          continue
        }
        const count = Math.ceil(this.width/(h*1.64)), cell = this.width/count
        for (let i=0;i<count;i++) {
          const t = this.start + (i+.5)*this.span/count
          const image = sampler.get(t,frames)
          const x = Math.round(cell*i)
          paint(ctx,image,x,0,Math.round(cell*(i+1))-x,h)
        }
        if (!this.drag || this.drag.type === 'seek') sampler.request(frames)
      }
    })
  }
  selection() {
    this.app.lower?.draw()
    const has = !!this.clip, w = this.width
    const x = has ? this.position(this.clip.start) : 0
    const y = has ? this.position(this.clip.end) : w
    const a=clamp(x,0,w), b=clamp(y,0,w)
    this.lanes.querySelector('.before').style.width = a+'px'
    this.lanes.querySelector('.after').style.width = (w-b)+'px'
    $('selection').hidden = !has || y < 0 || x > w
    $('selection').style.left = a+'px'
    $('selection').style.width = (b-a)+'px'
    $('handleIn').style.left = a+'px'
    $('handleIn').hidden = !has || x<-.5 || x>w+.5
    $('handleOut').style.left = b+'px'
    $('handleOut').hidden = !has || y<-.5 || y>w+.5
    const marker=$('spotMarker'), point=$('spotPoint'), spot=this.clip?.banner
    const pos=spot?this.position(atPause(this.clip)):-1
    marker.hidden=!spot||pos<-.5||pos>w+.5
    if (!marker.hidden) {
      marker.style.left=clamp(pos,0,w)+'px'
      marker.classList.toggle('to-left',pos>w-100||y-pos<85&&pos-x>85)
      point.querySelector('span').textContent='+'+String(round(spot.duration)).replace('.',',')+' с'
      point.title='Баннер в '+time(atPause(this.clip))+' · Нажмите для просмотра или перетащите'
    }
  }
  cursor(pos,follow=false) {
    this.app.lower?.updateCursor()
    if (follow && this.atZoom && (pos < this.start || pos > this.start+this.span)) this.view(pos-this.span*.15,this.span)
    const x = this.position(pos)
    $('playhead').hidden = !this.duration || x < -.5 || x>this.width+.5
    $('playhead').style.left = clamp(x,0,this.width)+'px'
  }

  bind() {
    const point=$('spotPoint')
    point.onpointerdown=e=>{
      if (e.button!==0||!e.isPrimary||!this.clip?.banner) return
      e.preventDefault()
      e.stopPropagation()
      this.app.player.pause()
      const {start,end,banner}=this.clip,at=banner.at,span=this.span
      point.setPointerCapture(e.pointerId)
      let moved=false
      point.onpointermove=ev=>{
        const dx=ev.clientX-e.clientX
        if (!moved&&Math.abs(dx)<3) return
        if (!moved) { this.app.checkpoint();moved=true }
        banner.at=clamp(round(at+dx*span/this.width),0,end-start)
        this.app.player.seek(atPause(this.clip))
        this.selection()
        this.drawStrips()
      }
      point.onlostpointercapture=()=>{
        point.onpointermove=null
        if (moved) this.app.save()
        this.app.player.previewInsert()
        $('play').focus({preventScroll:true})
      }
    }
    point.onclick=e=>{ if (!e.detail) this.app.player.previewInsert() }
    this.lanes.onwheel = e => {
      if (!this.duration || e.ctrlKey) return
      e.preventDefault()
      if (e.shiftKey || Math.abs(e.deltaX)>Math.abs(e.deltaY)) this.view(this.start+(e.deltaX||e.deltaY)*this.span/this.width, this.span)
      else this.zoom(Math.exp(clamp(e.deltaY,-150,150)*.003),this.at(e.clientX))
    }
    $('zoomIn').onclick = () => this.zoom(.56)
    $('zoomOut').onclick = () => this.zoom(1/.56)
    $('zoom').oninput = e => this.zoom(this.duration/Math.pow(this.zoomMax,Number(e.target.value)/1000)/this.span)
    $('fitSelection').onclick = () => this.atZoom ? this.view(0,this.duration) : this.fit()
    const overview = $('overview'), thumb = $('viewport')
    overview.onpointerdown = e => {
      if (e.button!==0) return
      const offset = e.target === thumb ? e.clientX-thumb.getBoundingClientRect().left : thumb.clientWidth/2
      const bounds = overview.getBoundingClientRect()
      const move = ev => this.view((ev.clientX-bounds.left-offset)/(bounds.width-thumb.offsetWidth)*(this.duration-this.span), this.span)
      overview.setPointerCapture(e.pointerId)
      move(e)
      overview.onpointermove = move
      overview.onlostpointercapture = () => { overview.onpointermove = null }
    }
    this.lanes.onpointerdown = e => {
      if (!this.duration || e.button!==0 || !e.isPrimary) return
      e.preventDefault()
      const type = ({handleIn:'start',handleOut:'end',selection:'move'})[e.target.id] || 'seek'
      this.app.player.pause()
      const initial = {...this.clip}
      const originalAt = initial.banner?.at
      const span = this.span, left = this.start
      const x = e.clientX
      this.drag = {type}
      this.lanes.setPointerCapture(e.pointerId)
      if (type !== 'seek') this.app.checkpoint()
      const move = ev => {
        if (type === 'seek') {
          this.app.player.seek(clamp(left+this.at(ev.clientX)*span,0,this.duration))
          return
        }
        const dt = (ev.clientX-x)*span/this.width
        if (this.clip.banner) this.clip.banner.at=originalAt
        if (type==='move') {
          const begin = clamp(round(initial.start+dt),0,this.duration-(initial.end-initial.start))
          this.app.setBounds(begin,begin+initial.end-initial.start,'start')
        } else {
          if (type==='start') this.app.setBounds(round(initial.start+dt), initial.end,'start')
          else this.app.setBounds(initial.start,round(initial.end+dt),'end')
        }
      }
      move(e)
      this.lanes.onpointermove = move
      this.lanes.onlostpointercapture = () => {
        this.lanes.onpointermove = null
        this.drag = null
        this.drawStrips()
        this.app.save()
      }
    }
  }
}
