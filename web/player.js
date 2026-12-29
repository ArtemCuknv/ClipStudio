import { $, all, clamp, setTime, time, projectDimensions, isSolo, paint, toast, rangeFill } from './core.js'
import { applyBox, boxFor, atPause } from './placement.js'
import { icon } from './icons.js'
import { bottomAt } from './queue.js'
import { lowerTime } from './lower.js'

export class Player {
  constructor(editor) {
    this.app = editor
    this.video = { top:$('topVideo'), bottom:$('bottomVideo') }
    this.blurVideo = document.createElement('video')
    Object.assign(this.blurVideo.style,{position:'absolute',objectFit:'cover',pointerEvents:'none',zIndex:'0',display:'none'})
    this.blurVideo.muted=true
    this.blurVideo.playsInline=true
    this.blurVideo.addEventListener('loadedmetadata',()=>this.syncBlur())
    this.pos = 0
    this.playing = false
    this.session = 0
    this.panes = Object.fromEntries(all('[data-pane]').map(el => [el.dataset.pane, el]))
    this.panes.top.prepend(this.blurVideo)
    Object.assign(this.video.top.style,{zIndex:'1'})
    this.observer = new ResizeObserver(() => this.layout())
    this.observer.observe($('stage'))
    this.insert = $('insertVideo')
    this.inPause = this.passed = false
    for (const v of [this.video.top,this.insert]) {
      v.addEventListener('ended', () => { if (this.playing&&this.clock===v&&v.ended) this.tick() })
      v.addEventListener('timeupdate', () => { if (this.playing&&this.clock===v) this.tick() })
      v.addEventListener('waiting', () => { if (this.playing&&this.clock===v) this.video.bottom.pause() })
      v.addEventListener('playing', () => { if (this.playing&&this.clock===v) this.syncBottom(true) })
    }
    this.insert.addEventListener('error',()=>{
      if (!this.clip?.banner || !this.insert.hasAttribute('src')) return
      if (this.inPause) this.pause()
      toast('Не удалось открыть баннер. Нажмите «Баннер», чтобы заменить файл.',5500)
    })
    for (const v of [this.video.bottom,$('bottomStandby')]) {
      v.loop=false
      v.addEventListener('loadedmetadata',()=>{
        if (v===this.video.bottom) this.syncBottom(true)
        else if (v!==this.video.bottom && v.standbyOffset>0) v.currentTime=v.standbyOffset
      })
      v.addEventListener('canplay',()=>{
        if (v===this.video.bottom && this.playing && v.paused) this.syncBottom()
      })
    }
    this.video.top.addEventListener('error', () => this.pause())
    this.bind()
  }
  get clock() { return this.inPause ? this.insert : this.video.top }
  loadInsert() {
    this.pause()
    const b=this.clip?.banner
    this.passed=false
    this.showInsert(false)
    $('spotButton').disabled=!this.clip
    $('spotButton').classList.toggle('set',!!b)
    $('spotButton').title=b?'Настроить баннер · '+b.name+' (B)':'Баннер на паузе (B)'
    const url=b?'/media/'+encodeURIComponent(b.id)+(b.proxy?'/preview':''):null
    if (this.insert.getAttribute('src')!==url) {
      if (url) this.insert.src=url
      else this.insert.removeAttribute('src')
      this.insert.load()
    }
    if (b) {
      this.insert.volume=b.volume/100
      this.insert.muted=!b.volume
      $('spotSeek').max=b.duration
    }
  }
  showInsert(visible) {
    this.inPause=visible
    this.insert.hidden=$('spotClock').hidden=!visible
    $('sourceClock').hidden=visible
    $('frame').classList.toggle('in-pause',visible)
    this.layout()
  }
  previewInsert(play=false) {
    const b=this.clip?.banner
    if (!b) return
    this.pause()
    this.passed=false
    this.pos=atPause(this.clip)
    this.stopAt=this.clip.end
    const frame=1/(this.app.media.top?.fps||30)
    this.video.top.currentTime=Math.min(this.pos,Math.max(this.clip.start,this.clip.end-frame))
    this.insert.currentTime=0
    this.showInsert(true)
    this.syncBottom(true)
    this.indicator()
    if (play) this.run()
  }
  leaveInsert() {
    if (!this.inPause) return
    const resume=this.playing
    this.pause()
    this.passed=true
    this.showInsert(false)
    this.video.top.currentTime=this.pos
    this.syncBlur()
    this.syncBottom(true)
    this.indicator()
    if (resume && this.pos<this.stopAt-.004) this.run()
  }
  scrubInsert(value) {
    if (!this.inPause) return
    if (value>=this.clip.banner.duration) { this.leaveInsert(); return }
    this.insert.currentTime=clamp(value,0,this.clip.banner.duration)
    this.syncBottom(true)
    this.indicator()
  }
  step(direction,large) {
    if (this.inPause) {
      const dt=large?5:1/this.state.fps
      this.pause()
      const t=this.insert.currentTime+direction*dt
      if (t<-.001) this.app.jump(this.pos+t)
      else this.scrubInsert(t)
    } else this.app.jump(this.pos+direction*(large?5:1/this.app.media.top.fps))
  }
  get state() { return this.app.state }
  get clip() { return this.app.clip }
  get duration() { return this.app.duration }
  get lowerTime() {
    return this.clip ? lowerTime(this.clip,this.pos,this.inPause,this.passed,this.insert.currentTime) : 0
  }
  layout() {
    const {ratio,split,contrast,width,layout} = this.state
    const dims = projectDimensions(this.app,width)
    const full = !!document.fullscreenElement
    const stage = $('frame').parentElement
    const margin = full ? 0 : stage.clientWidth < 500 ? 26 : 44
    const h = Math.min(stage.clientHeight - margin,(stage.clientWidth - margin) * dims.height / width)
    const w = Math.round(h * width / dims.height)
    if (w <= 0) return
    const boundary = isSolo(this.state) ? Math.round(h) : Math.round(h * dims.boundary / dims.height)
    Object.assign($('frame').style,{ width:w + 'px', height:Math.round(h) + 'px' })
    this.panes.top.style.height = boundary + 'px'
    this.panes.bottom.style.height = Math.max(0,Math.round(h) - boundary) + 'px'
    $('divide').style.top = boundary + 'px'
    $('divide').setAttribute('aria-valuenow',split)
    $('divide').hidden=isSolo(this.state)
    this.video.top.style.filter = 'contrast(' + (100 + contrast) + '%)'
    const blurRadius=w*(this.state.blurStrength??55)/1000
    this.blurVideo.style.inset=-blurRadius+'px'
    this.blurVideo.style.width='calc(100% + '+(2*blurRadius)+'px)'
    this.blurVideo.style.height='calc(100% + '+(2*blurRadius)+'px)'
    this.blurVideo.style.filter='blur('+blurRadius+'px) contrast('+(100+contrast)+'%)'
    for (const key of ['top','bottom']) {
      const t = this.state[key], el = this.video[key], pane = this.panes[key]
      pane.classList.toggle('has-video', !!this.app.media[key])
      pane.classList.toggle('can-move', !!this.app.media[key] && t.fit === 'cover' && !(key==='top' && ['blur','original'].includes(layout)))
      el.style.objectFit = key==='top' && layout==='blur' ? 'contain' : t.fit
      el.style.objectPosition = key==='top' && ['blur','original'].includes(layout) ? '50% 50%' : t.fit === 'cover' ? (t.x*100) + '% ' + (t.y*100) + '%' : '50% 50%'
      el.volume = t.volume / 100
      el.muted = !t.volume || this.inPause || (key==='bottom' && isSolo(this.state))
    }
    this.blurVideo.style.display=layout==='blur'?'block':'none'
    if (layout==='blur') {
      const src=this.app.media.top?.url
      if (src && this.blurVideo.getAttribute('src')!==src) { this.blurVideo.src=src;this.blurVideo.load() }
      if (!src && this.blurVideo.hasAttribute('src')) {this.blurVideo.removeAttribute('src');this.blurVideo.load()}
      this.syncBlur()
    } else if (this.blurVideo.hasAttribute('src')) {
      this.blurVideo.pause()
      this.blurVideo.removeAttribute('src')
      this.blurVideo.load()
    }
    if (this.inPause && this.clip?.banner) applyBox(this.clip.banner,dims,this.insert)
    this.app.captions?.paint()
  }
  poster() {
    const canvas = $('poster')
    const dims = projectDimensions(this.app,180)
    canvas.width = dims.width
    canvas.height = dims.height
    const ctx = canvas.getContext('2d')
    ctx.fillStyle = '#000'
    ctx.fillRect(0,0,dims.width,dims.height)
    ctx.filter = 'contrast(' + (100 + this.state.contrast) + '%)'
    const solo=isSolo(this.state), layout=this.state.layout
    if (solo && layout==='blur') {
      const bleed=dims.width*(this.state.blurStrength??55)/1000
      ctx.save()
      ctx.filter='blur('+bleed+'px) contrast('+(100+this.state.contrast)+'%)'
      paint(ctx,this.video.top,-bleed,-bleed,dims.width+2*bleed,dims.height+2*bleed,{fit:'cover',x:.5,y:.5})
      ctx.restore()
      paint(ctx,this.video.top,0,0,dims.width,dims.height,{fit:'contain'})
    } else paint(ctx,this.video.top,0,0,dims.width,solo?dims.height:dims.boundary,this.state.top)
    ctx.filter = 'none'
    if (!solo && !this.video.bottom.hidden) paint(ctx,this.video.bottom,0,dims.boundary,dims.width,dims.height - dims.boundary,this.state.bottom)
    if (this.inPause&&this.insert.readyState>=2) {
      const box=boxFor(this.clip.banner,dims)
      ctx.drawImage(this.insert,box.x,box.y,box.width,box.height)
    }
  }
  clearStandby() {
    const spare=$('bottomStandby')
    if (!spare.hasAttribute('src')) return
    spare.pause()
    spare.removeAttribute('src')
    spare.load()
  }
  useBottom(item,next,nextOffset=0) {
    const queue=this.app.queue
    let active=this.video.bottom, spare=$('bottomStandby')
    if (active.getAttribute('src')!==item.url) {
      active.pause()
      if (spare.getAttribute('src')===item.url) {
        active.hidden=active.muted=true
        active.id='bottomStandby'
        spare.id='bottomVideo'
        spare.style.cssText=active.style.cssText
        spare.hidden=false
        spare.volume=this.state.bottom.volume/100
        spare.muted=!this.state.bottom.volume || this.inPause
        this.video.bottom=spare
        spare=active
        active=this.video.bottom
      } else {
        active.src=item.url
        active.load()
      }
    }
    queue.mark(item.index)
    spare.standbyOffset=nextOffset
    if (!next || next.url===item.url) this.clearStandby()
    else if (spare.getAttribute('src')!==next.url) {
      spare.muted=true
      spare.src=next.url
      spare.load()
    } else if (spare.readyState>0 && Math.abs(spare.currentTime-nextOffset)>.001 && !spare.seeking) spare.currentTime=nextOffset
    return active
  }
  syncBottom(force = false) {
    if (isSolo(this.state)) {
      this.video.bottom.pause();this.video.bottom.hidden=true
      const spare=$('bottomStandby');spare.pause();spare.hidden=true
      this.app.queue.mark(-1);this.bottomPiece=null
      return
    }
    const m = this.app.media.bottom, queue=this.app.queue
    if (queue.changing) return
    const b=this.clip?.banner
    const choice=m && bottomAt(queue.items,this.clip,this.lowerTime)
    if (!choice) {
      this.video.bottom.pause()
      this.video.bottom.hidden=true
      this.bottomPiece=null
      queue.mark(-1)
      return
    }
    const {item,local:wanted,piece,next,nextOffset,ended}=choice
    const video=this.useBottom(item,next,nextOffset)
    video.hidden=false
    force=force || piece!==this.bottomPiece
    this.bottomPiece=piece
    if (video.readyState===0) return
    if ((force || (!video.seeking && Math.abs(video.currentTime - wanted) > .115)) && Math.abs(video.currentTime - wanted) > .003) {
      video.currentTime = Math.min(wanted, item.duration - .002)
    }
    if (!this.playing || ended || this.pos < this.clip.start || this.inPause&&b?.pauseBottom) video.pause()
    else if (video.paused && !video.ended && this.clock.readyState >= 2 && !this.clock.paused) video.play().catch(() => {})
  }
  syncBlur() {
    const v=this.blurVideo, top=this.video.top
    if (this.state.layout!=='blur') { if (!v.paused) v.pause();return }
    if (v.readyState>0 && !v.seeking && Math.abs(v.currentTime-top.currentTime)>.12) v.currentTime=top.currentTime
    if (this.playing && !this.inPause && !top.paused && v.paused) v.play().catch(()=>{})
    else if ((!this.playing || this.inPause || top.paused) && !v.paused) v.pause()
  }
  seek(n,passed=false) {
    this.pause()
    if (this.inPause) this.showInsert(false)
    this.pos = clamp(n || 0,0,this.duration || 0)
    this.passed = !!this.clip?.banner && (passed || this.pos > atPause(this.clip)+.0001)
    if (this.duration && this.video.top.readyState > 0) this.video.top.currentTime = this.pos
    this.syncBlur()
    this.syncBottom(true)
    this.indicator()
  }
  indicator() {
    setTime($('current'),this.pos)
    if (this.inPause) {
      const left=Math.max(0,this.clip.banner.duration-this.insert.currentTime)
      $('spotSeek').value=this.insert.currentTime
      rangeFill($('spotSeek'))
      $('spotLeft').textContent=left>=60?time(left,false):left.toFixed(1).replace('.',',')+' с'
    }
    this.app.timeline?.cursor(this.pos,this.playing)
    this.app.captions?.paint()
  }
  updateButton() {
    this.app.captions?.updatePlay()
    $('play').innerHTML = $('fullPlay').innerHTML = icon(this.playing ? 'pause' : 'play')
    $('play').setAttribute('aria-label', this.playing ? 'Пауза' : 'Воспроизвести')
  }
  pause() {
    if (!this.playing) return
    this.session++
    this.playing = false
    cancelAnimationFrame(this.raf)
    this.video.top.pause()
    this.video.bottom.pause()
    this.insert.pause()
    this.blurVideo.pause()
    this.updateButton()
  }
  tick() {
    if (!this.playing) return
    if (this.inPause) {
      if (this.insert.ended || this.insert.currentTime>=this.clip.banner.duration) {
        this.leaveInsert()
        return
      }
    } else {
      this.pos = this.video.top.currentTime
      if (this.clip?.banner && !this.passed && this.stopAt===this.clip.end &&
          (this.pos>=atPause(this.clip)-.001 || this.video.top.ended)) {
        this.previewInsert(true)
        return
      }
      if (this.pos >= this.stopAt - .001 || this.video.top.ended) {
        this.seek(this.stopAt)
        this.passed=true
        return
      }
    }
    this.syncBottom()
    this.syncBlur()
    this.indicator()
  }
  toggle() {
    if (!this.duration || !this.clip) return
    if (this.playing) { this.pause(); return }
    if (!this.inPause) {
      if (!this.passed&&this.clip.banner&&Math.abs(this.pos-atPause(this.clip))<.001) {
        this.previewInsert(true)
        return
      }
      if (Math.abs(this.pos - this.clip.end) < .015 || this.pos >= this.duration - .015) this.seek(this.clip.start)
      this.stopAt = this.pos > this.clip.end || this.pos < this.clip.start ? this.duration : this.clip.end
      if (!this.passed&&this.clip.banner&&Math.abs(this.pos-atPause(this.clip))<.001) {
        this.previewInsert(true)
        return
      }
    }
    this.run()
  }
  async run() {
    this.playing = true
    this.updateButton()
    const token = ++this.session
    try {
      const play = this.clock.play()
      this.syncBottom(true)
      await play
      if (token !== this.session) return
      const step = () => {
        if (token !== this.session || !this.playing) return
        this.tick()
        if (token === this.session && this.playing) this.raf = requestAnimationFrame(step)
      }
      step()
    } catch {
      if (this.session !== token) return
      this.pause()
      toast(this.inPause?'Не удалось воспроизвести баннер. Выберите другой файл или пропустите вставку.':
        'Не удалось воспроизвести верхнее видео. Попробуйте выбрать другой файл.')
    }
  }
  async fullscreen() {
    try {
      if (document.fullscreenElement) await document.exitFullscreen()
      else await $('stage').requestFullscreen()
    } catch { toast('Полноэкранный режим недоступен в этом браузере.') }
  }
  bind() {
    $('spotSeek').oninput=e=>this.scrubInsert(Number(e.target.value))
    $('spotSkip').onclick=()=>this.leaveInsert()
    this.insert.onclick=$('play').onclick = $('fullPlay').onclick = () => this.toggle()
    $('prev').onclick = () => this.app.jump(this.clip.start)
    $('next').onclick = () => this.app.jump(this.clip.end)
    $('fullscreen').onclick = () => this.fullscreen()
    document.addEventListener('fullscreenchange', () => {
      $('fullscreen').innerHTML = icon(document.fullscreenElement ? 'restore' : 'fullscreen')
      this.layout()
    })
    const divide = $('divide')
    divide.onpointerdown = e => {
      if (e.button !== 0) return
      e.preventDefault()
      this.app.checkpoint()
      divide.classList.add('drag')
      divide.setPointerCapture(e.pointerId)
      const bounds = $('frame').getBoundingClientRect()
      divide.onpointermove = event => {
        const val = Math.round(100 * (event.clientY - bounds.top) / bounds.height)
        this.app.setSplit(val)
        $('previewFlash').hidden = false
        $('previewFlash').textContent = this.state.split + ' / ' + (100-this.state.split)
      }
      divide.onlostpointercapture = () => {
        divide.onpointermove = null
        divide.classList.remove('drag')
        $('previewFlash').hidden = true
      }
    }
    divide.onkeydown = e => {
      if (!['ArrowDown','ArrowUp'].includes(e.key)) return
      e.stopPropagation()
      e.preventDefault()
      this.app.checkpoint()
      this.app.setSplit(this.state.split + (e.key === 'ArrowDown' ? 1 : -1))
    }
    for (const [which,pane] of Object.entries(this.panes)) {
      let timer
      pane.onpointerdown = e => {
        if (!this.app.media[which] || e.button !== 0 || !e.isPrimary) return
        const fixed=which==='top' && ['blur','original'].includes(this.state.layout)
        const video = this.video[which], t = this.state[which]
        const scale = Math.max(pane.clientWidth/video.videoWidth, pane.clientHeight/video.videoHeight)
        const extraW = scale*video.videoWidth-pane.clientWidth, extraH = scale*video.videoHeight-pane.clientHeight
        const x = t.x, y = t.y
        let moving = false
        pane.setPointerCapture(e.pointerId)
        pane.onpointermove = evt => {
          if (fixed) return
          const dx = evt.clientX-e.clientX, dy = evt.clientY-e.clientY
          if (!moving && Math.hypot(dx,dy) < 4) return
          if (!moving) {
            moving = true
            this.app.checkpoint()
            clearTimeout(timer); timer = 0
            pane.classList.add('is-moving')
          }
          if (t.fit !== 'cover') return
          if (extraW > 1) t.x = clamp(x-dx/extraW,0,1)
          if (extraH > 1) t.y = clamp(y-dy/extraH,0,1)
          this.layout()
        }
        pane.onpointerup = () => {
          if (!moving && !timer) timer = setTimeout(() => {timer = 0;this.toggle()},210)
          else if (moving) this.app.save()
        }
        pane.onlostpointercapture = () => {
          pane.onpointermove = pane.onpointerup = null
          pane.classList.remove('is-moving')
        }
      }
      pane.ondblclick = e => {
        if (e.target.closest('button')) return
        clearTimeout(timer); timer = 0
        if (which==='top' && ['blur','original'].includes(this.state.layout)) return
        this.app.checkpoint()
        this.state[which].x = this.state[which].y = .5
        this.layout()
        this.app.save()
      }
    }
  }
}
