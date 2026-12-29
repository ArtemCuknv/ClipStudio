import { bottomAt } from './queue.js'
import { $,api,clamp,round,time,seconds,setTime,pad,projectDimensions,isSolo,rangeFill,fileReady,toast,chooseVideo } from './core.js'
import { icon } from './icons.js'
import { applyBox,boxFor,byArea,byDimension,dragCorner,place,atPause } from './placement.js'

const numberFields = {spotArea:'area',spotWidth:'width',spotHeight:'height',spotX:'x',spotY:'y'}
const secs = n=>String(round(n)).replace('.',',')+' с'
const empty = video=>{ video.pause();video.removeAttribute('src');video.load() }

export function bannerDraft(clip,cursor) {
  if (clip.banner) return {...clip.banner}
  const length=clip.end-clip.start
  const at=cursor>.001 && cursor<length-.001 ? cursor : length/2
  return {at:Math.min(round(at),length),area:.25,x:.5,y:.5,lock:true,volume:100,pauseBottom:true}
}

export class PauseEditor {
  constructor(app) {
    this.app=app
    this.dialog=$('spotDialog')
    this.video=$('spotSample')
    this.background={top:$('spotTop'),bottom:$('spotBottom')}
    this.blurBackground=document.createElement('video')
    Object.assign(this.blurBackground.style,{position:'absolute',objectFit:'cover',pointerEvents:'none',zIndex:'0',display:'none'})
    this.blurBackground.muted=true
    this.blurBackground.playsInline=true
    $('spotFrame').prepend(this.blurBackground)
    this.background.top.style.position='relative'
    this.background.top.style.zIndex='1'
    this.blurBackground.addEventListener('loadedmetadata',()=>this.syncTopBackground())
    this.observer=new ResizeObserver(()=>this.layout())
    this.observer.observe($('spotStage'))
    this.bind()
  }
  get clip() { return this.app.clip }
  get length() { return this.clip.end-this.clip.start }
  get dims() {
    return projectDimensions(this.app)
  }
  get cursor() { return clamp(this.app.player.pos-this.clip.start,0,this.length) }
  async open() {
    if (this.app.busy || !this.clip || this.dialog.open) return
    this.app.player.pause()
    const b=this.clip.banner
    this.draft=bannerDraft(this.clip,this.cursor)
    this.item=null
    this.dialog.querySelector('#spotSave span').textContent=b?'Сохранить':'Добавить'
    $('spotFragment').textContent='Фрагмент '+pad(this.app.state.active+1)
    $('spotAll').checked=false
    $('spotAllRow').hidden=this.app.state.clips.length<2
    $('spotHold').checked=this.draft.pauseBottom
    $('spotRemove').hidden=!b
    $('spotRemove').title='Удалить баннер из этого фрагмента'
    $('spotError').hidden=$('spotLimit').hidden=$('spotBox').hidden=true
    $('spotName').textContent='Открываем видео…'
    $('spotMeta').textContent=''
    $('spotWhen').max=this.length
    $('spotEnd').textContent=time(this.length,this.length<1)
    $('spotVolume').value=this.draft.volume
    $('spotCanvas').textContent='Кадр '+this.dims.width+' × '+this.dims.height+' пикс.'
    $('spotWidth').max=this.dims.width
    $('spotHeight').max=this.dims.height
    this.setBusy(true)
    this.dialog.showModal()
    this.dialog.scrollTop=0
    this.layout()
    this.updateAt()
    for (const [k,v] of Object.entries(this.background)) {
      if (k==='bottom' && isSolo(this.app.state)) {empty(v);continue}
      const t=this.app.state[k]
      v.muted=true
      if (k==='bottom') {
        v.style.objectFit=t.fit
        v.style.objectPosition=t.fit==='cover'?100*t.x+'% '+100*t.y+'%':'50% 50%'
      }
      v.style.filter=k==='top'?'contrast('+(100+this.app.state.contrast)+'%)':'none'
      v.loop=false
      const url=this.app.player.video[k].getAttribute('src')
      if (url) {
        v.onloadedmetadata=()=>this.sync(true)
        v.src=url
        v.load()
      } else empty(v)
    }
    await this.choose(b?.id || 'demo-banner',true)
  }
  close() {
    ++this.requestId
    for (const v of Object.values(this.background)) {
      v.onloadedmetadata=null
      empty(v)
    }
    empty(this.video)
    empty(this.blurBackground)
    this.item=null
    this.previewButton()
  }
  setBusy(busy) {
    this.loading=busy
    $('spotPick').disabled=$('spotStock').disabled=$('spotPath').disabled=busy
    $('spotPick').title=busy?'Открываем видео…':'Выбрать видео с компьютера'
    for (const node of this.dialog.querySelectorAll('.spot-size input,.spot-size button,#spotPlay,#spotScrub,#spotSave'))
      node.disabled=busy||!this.item
    $('spotVolume').disabled=busy||!this.item?.audio
  }
  error(message) {
    $('spotError').hidden=!message
    $('spotError').textContent=message||''
  }
  async choose(source,initial=false) {
    if (this.loading && !initial) return
    const serial=++this.requestId
    this.video.pause()
    this.setBusy(true)
    this.error('')
    try {
      const file=typeof source==='string' ? await api.request('info',{id:source}) :
        source instanceof File ? await this.app.dialogs.drop(source) : source
      if (!file || serial!==this.requestId) return
      const m=await this.app.prepare(file)
      if (!m || serial!==this.requestId) return
      this.video.muted=true
      try { await fileReady(this.video,m.url) }
      catch (err) {
        if (this.item && serial===this.requestId) {
          await fileReady(this.video,this.item.url)
          this.sound()
        }
        throw err
      }
      if (serial!==this.requestId) return
      this.item=m
      const b=this.draft
      if (!b.aspect || b.lock) b.aspect=m.width/m.height
      Object.assign(b,{id:m.id,proxy:m.proxy,duration:m.duration,name:m.name})
      $('spotName').title=$('spotName').textContent=m.name
      $('spotMeta').textContent=m.width+' × '+m.height+'  ·  '+secs(m.duration)
      $('spotStock').hidden=m.id==='demo-banner'
      $('spotBox').hidden=false
      $('spotScrub').max=m.duration
      this.video.currentTime=Math.min(1.05,m.duration*.22)
      this.sound()
      this.updateAt()
      this.setArea(b.area)
      this.progress()
      this.sync(true)
      if (initial&&document.activeElement===this.dialog.querySelector('[data-close]'))
        $('spotBox').focus({preventScroll:true})
    } catch (e) {
      if (serial!==this.requestId) return
      if (!this.item) {
        $('spotName').textContent='Выберите видео'
        $('spotMeta').textContent=''
        $('spotStock').hidden=source==='demo-banner'
      }
      this.error(e.message)
    } finally { if (serial===this.requestId) this.setBusy(false) }
  }
  layout() {
    if (!this.dialog.open) return
    const d=this.dims,stage=$('spotStage'),frame=$('spotFrame')
    const scale=Math.min((stage.clientWidth-26)/d.width,(stage.clientHeight-25)/d.height)
    frame.style.width=d.width*scale+'px'
    frame.style.height=d.height*scale+'px'
    this.background.top.style.height=100*d.boundary/d.height+'%'
    this.background.bottom.style.height=100*(d.height-d.boundary)/d.height+'%'
    const solo=isSolo(this.app.state),layout=this.app.state.layout
    this.background.top.style.objectFit=layout==='blur'?'contain':this.app.state.top.fit
    this.background.top.style.objectPosition=layout==='blur'||layout==='original'||this.app.state.top.fit==='contain'?'50% 50%':`${this.app.state.top.x*100}% ${this.app.state.top.y*100}%`
    this.background.bottom.hidden=solo
    $('spotHold').parentElement.hidden=solo
    const radius=d.width*scale*(this.app.state.blurStrength??55)/1000
    frame.style.setProperty('--spot-bleed',radius+'px')
    Object.assign(this.blurBackground.style,{display:layout==='blur'?'block':'none',inset:-radius+'px',width:`calc(100% + ${2*radius}px)`,height:`calc(100% + ${2*radius}px)`,filter:`blur(${radius}px) contrast(${100+this.app.state.contrast}%)`})
    if(layout==='blur') this.syncTopBackground()
    if (this.item) this.geometry()
  }
  syncTopBackground() {
    const mirror=this.blurBackground,top=this.background.top
    if (this.app.state.layout!=='blur') { if (!mirror.paused) mirror.pause();return }
    const src=this.app.media.top?.url
    if (src&&mirror.getAttribute('src')!==src) { mirror.src=src;mirror.load();return }
    if (mirror.readyState&&top.readyState&&!mirror.seeking&&Math.abs(mirror.currentTime-top.currentTime)>.1) mirror.currentTime=top.currentTime
    if (!mirror.paused) mirror.pause()
  }
  sync(seekMain=false) {
    if (!this.dialog.open) return
    const {top,bottom}=this.background, b=this.draft
    if (top.readyState && seekMain) {
      const frame=1/(this.app.media.top?.fps||30)
      top.currentTime=Math.min(this.clip.start+b.at,Math.max(this.clip.start,this.clip.end-frame))
    }
    this.syncTopBackground()
    const m=isSolo(this.app.state)?null:this.app.media.bottom
    const elapsed=b.at+(b.pauseBottom?0:this.video.currentTime)
    const choice=m && bottomAt(this.app.queue.items,{...this.clip,banner:b},elapsed)
    bottom.hidden=!choice
    if (!choice) { bottom.pause(); return }
    const {item,local:target,ended}=choice
    if (bottom.getAttribute('src')!==item.url) {
      bottom.src=item.url
      bottom.load()
      return
    }
    if (!bottom.readyState) return
    if ((seekMain||this.video.paused||!bottom.seeking&&Math.abs(bottom.currentTime-target)>.1) &&
        Math.abs(bottom.currentTime-target)>.002) bottom.currentTime=Math.min(target,item.duration-.001)
    if (b.pauseBottom||this.video.paused||ended) bottom.pause()
    else if (bottom.paused) bottom.play().catch(()=>{})
  }
  updateAt() {
    const b=this.draft
    b.at=clamp(b.at,0,this.length)
    setTime($('spotAt'),b.at)
    $('spotWhen').value=b.at
    rangeFill($('spotWhen'))
    this.summary()
    this.sync(true)
  }
  summary() {
    const b=this.draft
    const sound=this.item?.audio&&b.volume?'Звучит только баннер.':'Во время паузы звука нет.'
    const note=$('spotAll').checked&&this.app.state.clips.some(c=>c.end-c.start<b.at)?
      ' В коротких фрагментах вставка будет в конце.':''
    $('spotSummary').textContent='Пауза в '+time(this.clip.start+b.at)+' исходника. '+sound+
      ' Длительность с баннером — '+time(this.length+(b.duration||0))+'.'+note
  }
  sound() {
    const vol=this.item?.audio?this.draft.volume:0
    this.video.volume=vol/100
    this.video.muted=vol===0
    $('spotVolume').value=vol
    $('spotVolumeValue').textContent=this.item?.audio?vol+'%':'Без звука'
    rangeFill($('spotVolume'))
    this.summary()
  }
  setArea(n) {
    const limited=byArea(this.draft,this.dims,n)
    this.limit(limited)
    this.geometry()
  }
  limit(limited) {
    $('spotLimit').hidden=!limited
    if (limited) $('spotLimit').textContent='Размер ограничен краем кадра. Отключите замок, чтобы растянуть баннер.'
  }
  geometry(except=null) {
    if (!this.item) return
    const b=this.draft,d=this.dims
    const box=applyBox(b,d,$('spotBox'))
    const vals={...box,area:Math.max(.01,round(b.area*100))}
    for (const [id,key] of Object.entries(numberFields)) if (id!==except) $(id).value=vals[key]
    $('spotX').max=d.width-box.width
    $('spotY').max=d.height-box.height
    const lock=$('spotLock')
    lock.setAttribute('aria-pressed',String(b.lock))
    lock.title=b.lock?'Отключить сохранение пропорций':'Восстановить пропорции видео'
    lock.innerHTML=icon(b.lock?'lock':'unlock')
    $('spotProportions').textContent=b.lock?'Пропорции сохранены':'Свободный размер'
    $('spotBox').classList.toggle('tiny',Math.min($('spotBox').offsetWidth,$('spotBox').offsetHeight)<30)
  }
  editNumber(field,live) {
    if (!this.item) return
    const key=numberFields[field.id]
    const b=this.draft,d=this.dims,box=boxFor(b,d)
    const raw=field.value.trim().replace(/\s*%$/,'').replace(',','.')
    const n=key==='area'&&raw!==''?Number(raw):field.valueAsNumber
    if (!Number.isFinite(n)) { if (!live) this.geometry(); return }
    let limited=false
    if (key==='area') limited=byArea(b,d,clamp(n,.01,100)/100)
    else if (key==='width'||key==='height') {
      byDimension(b,d,key,Math.round(n))
      limited=b.lock&&Math.round(n)>boxFor(b,d)[key]
    } else place(b,d,key==='x'?n:box.x,key==='y'?n:box.y,box)
    this.limit(limited)
    this.geometry(live?field.id:null)
  }
  progress() {
    if (!this.dialog.open||!this.item) return
    const v=this.video
    $('spotScrub').value=v.currentTime
    rangeFill($('spotScrub'))
    $('spotNow').textContent=time(v.currentTime)+' / '+time(this.item.duration)
    this.sync()
  }
  previewButton() {
    $('spotPlay').innerHTML=icon(this.video.paused?'play':'pause')
    $('spotPlay').setAttribute('aria-label',this.video.paused?'Посмотреть баннер':'Пауза')
  }
  preview() {
    if (!this.item) return
    if (this.video.paused) this.video.play().catch(e=>{if (e.name!=='AbortError') this.error('Не удалось воспроизвести файл.')})
    else this.video.pause()
  }
  drag(e) {
    if (!this.item || e.button!==0 || !e.isPrimary) return
    e.preventDefault()
    const frame=$('spotFrame'), node=$('spotBox'), b=this.draft,d=this.dims
    const corner=e.target.dataset.corner,initial=boxFor(b,d),bounds=frame.getBoundingClientRect()
    node.focus({preventScroll:true})
    node.classList.add('dragging')
    node.setPointerCapture(e.pointerId)
    this.limit(false)
    node.onpointermove=event=>{
      const dx=(event.clientX-e.clientX)*d.width/bounds.width,dy=(event.clientY-e.clientY)*d.height/bounds.height
      if (corner) dragCorner(b,d,initial,corner,dx,dy)
      else {
        const x=initial.x+dx,y=initial.y+dy
        const cx=(d.width-initial.width)/2,cy=(d.height-initial.height)/2
        const snapX=!event.altKey&&Math.abs(cx-x)<4*d.width/bounds.width
        const snapY=!event.altKey&&Math.abs(cy-y)<4*d.height/bounds.height
        frame.classList.toggle('axis-x',snapX)
        frame.classList.toggle('axis-y',snapY)
        place(b,d,snapX?cx:x,snapY?cy:y,initial)
      }
      this.geometry()
    }
    node.onlostpointercapture=()=>{
      node.onpointermove=null
      frame.classList.remove('axis-x','axis-y')
      node.classList.remove('dragging')
    }
  }
  commit(remove=false) {
    if (!remove && (this.loading||!this.item)) return
    const app=this.app,draft=this.draft
    if (!remove && !Number.isFinite(seconds($('spotAt').value))) {
      this.error('Укажите секунды или время в формате 01:23.45.')
      $('spotAt').focus()
      return
    }
    const all=$('spotAll').checked
    const clips=all?app.state.clips:[this.clip]
    const prev=app.player.pos
    app.checkpoint()
    for (const clip of clips) {
      if (remove) delete clip.banner
      else clip.banner={...draft,at:clamp(draft.at,0,clip.end-clip.start)}
    }
    this.dialog.close()
    $('play').focus({preventScroll:true})
    this.video.pause()
    app.player.loadInsert()
    app.renderClips()
    app.revealClip()
    app.updateBounds()
    if (remove) app.player.seek(prev)
    else {
      app.player.previewInsert()
      app.timeline.ensure(atPause(this.clip))
    }
    app.save()
    toast((remove?'Баннер удалён':'Баннер сохранён')+(all?' · Фрагментов '+clips.length:''),1800)
  }
  bind() {
    this.requestId=0
    $('spotButton').onclick=$('spotEdit').onclick=()=>this.open()
    this.dialog.addEventListener('close',()=>this.close())
    $('spotPick').onclick=()=>{
      this.video.pause()
      chooseVideo(file=>this.choose(file),this.dialog)
    }
    $('spotPath').onclick=async()=>{
      this.video.pause()
      const item=await this.app.dialogs.fromDisk('spot')
      if (item) this.choose(item)
    }
    $('spotStock').onclick=()=>this.choose('demo-banner')
    const file=$('spotFile')
    this.dialog.ondragover=e=>{
      if (!e.dataTransfer.types.includes('Files')) return
      e.preventDefault()
      e.stopPropagation()
      e.dataTransfer.dropEffect='copy'
      file.classList.add('drop-active')
    }
    this.dialog.ondragleave=e=>{ if (!this.dialog.contains(e.relatedTarget)) file.classList.remove('drop-active') }
    this.dialog.ondrop=async e=>{
      e.preventDefault()
      e.stopPropagation()
      file.classList.remove('drop-active')
      const f=e.dataTransfer.files[0]
      if (!f||this.loading) return
      if (f.size>256*1024*1024) {
        this.video.pause()
        if (!await this.app.dialogs.confirm('Скопировать большой файл?','Перетаскивание создаёт локальную копию. Для открытия без копии можно указать путь к файлу.','Копировать')) return
      }
      this.choose(f)
    }
    $('spotAt').onfocus=e=>e.target.select()
    $('spotAt').onchange=e=>{
      const n=seconds(e.target.value)
      if (!Number.isFinite(n)) {this.error('Введите время, например 5,5 или 00:05.50.');return}
      this.error('')
      this.draft.at=n
      this.updateAt()
    }
    $('spotAt').onblur=()=>{ if (Number.isFinite(seconds($('spotAt').value))) this.updateAt() }
    $('spotWhen').oninput=e=>{this.draft.at=Number(e.target.value);this.updateAt();this.error('')}
    $('spotAtCursor').onclick=()=>{this.draft.at=this.cursor;this.updateAt();this.error('')}
    $('spotVolume').oninput=e=>{this.draft.volume=Number(e.target.value);this.sound()}
    $('spotHold').onchange=e=>{this.draft.pauseBottom=e.target.checked;this.sync(true)}
    $('spotAll').onchange=()=>{
      this.summary()
      $('spotRemove').title=$('spotAll').checked?'Удалить баннеры у всех фрагментов':'Удалить баннер из этого фрагмента'
    }
    $('spotPlay').onclick=()=>this.preview()
    this.video.onplay=()=>{
      this.previewButton()
      cancelAnimationFrame(this.raf)
      const step=()=>{
        this.progress()
        if (!this.video.paused && this.dialog.open) this.raf=requestAnimationFrame(step)
      }
      step()
    }
    this.video.onpause=()=>{this.previewButton();this.background.bottom.pause();this.progress()}
    this.video.ontimeupdate=()=>this.progress()
    $('spotScrub').oninput=e=>{this.video.currentTime=Number(e.target.value);this.progress()}
    for (const id of Object.keys(numberFields)) {
      const field=$(id)
      field.onfocus=()=>field.select()
      field.oninput=()=>this.editNumber(field,true)
      field.onblur=()=>this.geometry()
    }
    $('spotLock').onclick=()=>{
      const b=this.draft
      b.lock=!b.lock
      if (b.lock) b.aspect=this.item.width/this.item.height
      this.setArea(b.area)
    }
    $('spotQuarter').onclick=()=>this.setArea(.25)
    $('spotCenter').onclick=()=>{this.draft.x=this.draft.y=.5;this.geometry()}
    $('spotBox').onpointerdown=e=>this.drag(e)
    $('spotBox').onkeydown=e=>{
      const step=e.shiftKey?10:1
      const dir={ArrowUp:[0,-step],ArrowRight:[step,0],ArrowDown:[0,step],ArrowLeft:[-step,0]}[e.code]
      if (!dir || !this.item) return
      e.preventDefault()
      const d=this.dims,b=this.draft,box=boxFor(b,d)
      place(b,d,box.x+dir[0],box.y+dir[1],box)
      this.geometry()
    }
    this.dialog.addEventListener('keydown',e=>{
      if (e.code==='Space' && (e.target.matches('[data-close]')||!e.target.matches('button:focus-visible,input:not([type=range])'))) {
        e.preventDefault()
        this.preview()
      }
      if (e.key==='Enter'&&e.target.matches('input')) {e.preventDefault();e.target.blur()}
    })
    $('spotSave').onclick=()=>this.commit()
    $('spotRemove').onclick=()=>this.commit(true)
  }
}
