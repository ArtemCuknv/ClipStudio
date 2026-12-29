import { bindLayout,showLayout } from './solo.js'
import { $, all, api, isSolo, defaults, track, clamp, round, time, seconds, setTime, pad, snap, fileReady, rangeFill, toast, chooseVideo } from './core.js'
import { icons, icon } from './icons.js'
import { Player } from './player.js'
import { Timeline } from './timeline.js'
import { Dialogs } from './dialogs.js'
import { PauseEditor } from './pause.js'
import { CaptionEditor } from './captions.js'
import { BottomQueue } from './queue.js'
import { LowerEditor } from './lower-editor.js'
import { onePass, restoreLower } from './lower.js'
import { clipLength } from './placement.js'

const storageName = 'clipstudio.project.v1'
const tracks = ['top','bottom']

class Studio {
  constructor() {
    this.state = defaults()
    this.media = {top:null,bottom:null}
    this.volumeBeforeMute = {top:100,bottom:100}
    this.history = []
    this.queue = new BottomQueue(this)
    this.player = new Player(this)
    this.timeline = new Timeline(this)
    this.dialogs = new Dialogs(this)
    this.lower = new LowerEditor(this)
    this.pauseEditor = new PauseEditor(this)
    this.captions = new CaptionEditor(this)
    this.listObserver = new ResizeObserver(() => this.revealClip())
    this.listObserver.observe($('clipList'))
    this.busy = true
    this.bind()
  }
  get duration() { return this.media.top?.duration || 0 }
  get clip() { return this.state.clips[this.state.active] }
  async boot() {
    this.session = await api.init()
    if (!this.session.youtube) {
      $('youtube').disabled = true
      $('youtube').title = 'Для загрузки нужен yt-dlp.exe'
    }
    try {
      const previous = JSON.parse(localStorage.getItem(storageName))
      if (previous?.top && previous?.bottom && Array.isArray(previous.clips)) this.state = previous
    } catch { /* local storage can be disabled */ }
    await this.restore(this.state)
    if (this.session.job) {
      const item = await this.dialogs.follow(this.session.job)
      if (item && this.session.job.kind === 'youtube') await this.replace('top',item)
      if (item && this.session.job.kind === 'generate') await this.queue.add([item],this.queue.canAppend)
      if (item && this.session.job.kind === 'speech') this.captions.accept(item)
    }
    if (location.hash.startsWith('#video=')) await this.openDownloadLink()
    window.addEventListener('hashchange',()=>this.openDownloadLink())
  }
  async openDownloadLink() {
    const params=new URLSearchParams(location.hash.slice(1))
    const id=params.get('video')
    if (!/^[0-9a-f]{32}$/.test(id||'') || this.busy||this.dialogs.active) return
    history.replaceState(null,'',location.pathname+location.search)
    try {
      if (this.media.top?.id!==id) {
        const recent=await api.request('downloads')
        const item=recent.find(m=>m.id===id)
        if (!item) return toast('Видео не найдено. Откройте «YouTube» и выберите сохранённый ролик.',5500)
        await this.dialogs.openVideo(item)
      }
      if (this.media.top?.id===id && params.get('captions')==='ru' && !this.state.captions?.lines?.length)
        await this.captions.generate('source','ru')
    } catch (e) { toast(e.message,5500) }
  }
  save() {
    if (this.busy) return
    try { localStorage.setItem(storageName,JSON.stringify(this.state)) }
    catch {
      if (!this.storageWarning) toast('Сохранение в этом браузере отключено. Не закрывайте вкладку до экспорта.')
      this.storageWarning = true
    }
  }
  checkpoint() {
    const s = JSON.stringify(this.state)
    if (this.history.at(-1) !== s) this.history.push(s)
    if (this.history.length>40) this.history.shift()
  }
  async undo() {
    if (this.busy || this.dialogs.active) return
    const original = JSON.stringify(this.state)
    while (this.history.at(-1) === original) this.history.pop()
    if (!this.history.length) return toast('Больше нет изменений для отмены.')
    await this.restore(JSON.parse(this.history.pop()))
    toast('Изменение отменено',1400)
  }
  async restore(next) {
    this.busy = true
    this.player.pause()
    this.state = next
    const warnings = []
    await Promise.all(tracks.map(async key => {
      const id = this.state[key].id
      if (key==='top' && id && this.media[key]?.id === id) return
      try {
        if (key==='bottom') return await this.queue.restore(warnings)
        const m = id ? await api.request('info',{id}) : null
        await this.attach(key,m)
      } catch (e) {
        warnings.push(e.message)
        if (key==='bottom') await this.queue.install([])
        else await this.attach(key,null)
        this.state[key].id = null
      }
    }))
    if (this.duration) {
      if (!this.state.clips.length) this.state.clips = [{start:0,end:Math.min(30,this.duration)}]
      this.state.active = clamp(this.state.active,0,this.state.clips.length-1)
    } else {
      this.state.active = 0
      this.state.clips = []
    }
    restoreLower(this.state,this.queue.items)
    this.busy = false
    this.refresh()
    if (warnings.length) toast(warnings.join(' '),6500)
    else this.save()
  }
  async attach(key, media) {
    const video = this.player.video[key]
    const container = document.querySelector('[data-source="'+key+'"]')
    const thumb = container.querySelector('img')
    if (media) {
      video.muted = true
      await fileReady(video,media.url)
      const image = snap(video)
      if (image) thumb.src = image.toDataURL('image/jpeg',.9)
      thumb.hidden = !image
      this.timeline[key].set(media,image,key==='bottom'?this.queue.items:null)
    } else {
      video.removeAttribute('src')
      video.load()
      thumb.hidden = true
      thumb.removeAttribute('src')
      this.timeline[key].set(null)
    }
    this.media[key] = media
  }
  async prepare(m) {
    if (m.proxy || m.demo) return m
    const test = document.createElement('video')
    test.muted = true
    let needCopy = false
    try {
      if (['ac3','eac3','dts','truehd','pcm_s16le','pcm_s24le'].includes(m.audio)) needCopy = true
      else await fileReady(test,m.url)
    } catch { needCopy = true }
    finally { test.removeAttribute('src');test.load() }
    if (!needCopy) return m
    const ok = await this.dialogs.confirm('Подготовить предпросмотр?',
      'Браузер не поддерживает этот формат. Сделать локальную копию в меньшем разрешении? Это может занять время. Рендер пойдёт из оригинала.', 'Подготовить')
    if (!ok) return null
    return this.dialogs.follow(await api.request('preview',{id:m.id}))
  }
  async replace(key,item,initialTime=0) {
    if (this.busy) return
    if (key==='bottom') return this.queue.add([item])
    this.player.pause()
    const block = document.querySelector('[data-source="'+key+'"]')
    const old = this.media[key]
    this.busy = true
    block.classList.add('file-loading')
    try {
      const m = item ? await this.prepare(item) : null
      if (item && !m) return
      this.checkpoint()
      try { await this.attach(key,m) }
      catch (error) {await this.attach(key,old); throw error}
      this.state[key] = track(m?.id || null, key==='top'?100:0)
      if (key === 'top') {
        this.state.captions = null
        const start = m && initialTime>0 && initialTime<=m.duration-.1 ? initialTime : 0
        const end=m?(isSolo(this.state)?m.duration:Math.min(start+30,m.duration)):start
        const lower=this.clip?.lower ?? onePass(this.queue.items,0,end-start)
        this.state.clips = m ? [{start,end,lower}] : []
        this.state.active = 0
      }
      this.refresh(key==='top')
    } catch (e) { toast(e.message,5500) }
    finally {
      block.classList.remove('file-loading')
      this.busy = false
      this.save()
    }
  }
  pick(key) {
    if (this.busy||this.dialogs.active) return
    if (key==='bottom') return this.queue.pick()
    this.player.pause()
    chooseVideo(async file=>{
      if (this.busy||this.dialogs.active) return
      const item=await this.dialogs.drop(file)
      if (item) await this.replace(key,item)
    })
  }
  async demos() {
    if (this.busy) return
    const ok = await this.dialogs.confirm('Открыть пример?', 'Оба видео и настройки будут заменены примером. Исходные файлы останутся на компьютере.', 'Открыть')
    if (ok) { this.checkpoint(); await this.restore(defaults()) }
  }
  async swap() {
    if (!this.media.top || !this.media.bottom || this.busy) return
    const ok = await this.dialogs.confirm('Поменять видео местами?', (this.queue.multi?'Наверх перейдёт первый нижний файл, остальные будут убраны из проекта. ':'')+'Границы фрагментов, расстановка роликов, баннеры и текст сбросятся.', 'Поменять')
    if (!ok) return
    this.checkpoint()
    const s = this.state
    await this.restore({...s,top:track(s.bottom.id,100),bottom:track(s.top.id,0),active:0,captions:null,
      clips:[{start:0,end:Math.min(30,this.queue.items[0].duration)}]})
  }
  refresh(reset = true) {
    const s = this.state
    $('projectName').textContent = s.title
    document.title = s.title + ' — ClipStudio'
    for (const key of tracks) {
      const m = this.media[key]
      const node = document.querySelector('[data-source="'+key+'"]')
      node.querySelector('.file').hidden = !m
      node.querySelector('.meta strong').textContent = m?.name || ''
      node.querySelector('.meta strong').title = m?.name || ''
      node.querySelector('.meta small').textContent = m ? time(m.duration,false)+'  ·  '+m.width+'×'+m.height : ''
      node.querySelector('.source-actions span').textContent = m ? (key==='top'?'Заменить':'Заменить видео') : (key==='top'?'Файл':'Выбрать файл')
      node.querySelector('.source-actions .icon').outerHTML = icon(m?'swap':'folder')
    }
    $('swap').disabled = !this.duration || !this.media.bottom
    $('export').disabled = !this.duration
    for (const k of ['play','prev','next','start','end','current','setIn','setOut','splitClips','zoom','zoomIn','zoomOut','fitSelection']) $(k).disabled = !this.duration
    $('duration').textContent = time(this.duration)
    this.settings()
    this.select(s.active,reset)
  }
  settings() {
    const s = this.state
    showLayout(this)
    $('split').value = s.split
    $('splitValue').textContent = s.split+' / '+(100-s.split)
    $('contrast').value = s.contrast
    $('contrastValue').textContent = (s.contrast>0?'+':'')+s.contrast+'%'
    for (const key of tracks) {
      const t = s[key], hasAudio = !!this.media[key]?.audio
      const value = hasAudio ? t.volume : 0
      $(key+'Volume').value = value
      $(key+'Volume').disabled = !hasAudio
      $(key+'VolumeValue').textContent = hasAudio || !this.media[key] ? value+'%' : 'Без звука'
      for (const button of all('[data-mute="'+key+'"]')) {
        button.innerHTML = icon(value?'sound':'muted')
        button.disabled = !hasAudio
        button.title = !hasAudio ? 'В видео нет звуковой дорожки' : value?'Отключить звук':'Включить звук'
        button.setAttribute('aria-pressed',String(value>0))
      }
      for (const button of all('[data-fit="'+key+'"] button')) button.setAttribute('aria-pressed',String(button.dataset.value===t.fit))
    }
    all('input[type=range]').forEach(rangeFill)
    this.player.layout()
  }
  setSplit(value) {
    this.state.split = clamp(value,25,75)
    this.settings()
    this.save()
  }
  select(index,reset = false) {
    this.player.pause()
    this.state.active = clamp(index,0,Math.max(0,this.state.clips.length-1))
    this.lower.sync()
    this.player.loadInsert()
    this.captions.buttons()
    this.renderClips()
    this.player.seek(this.clip?.start || 0)
    this.player.layout()
    if (reset) this.timeline.reset()
    else if (this.clip && this.timeline.atZoom) this.timeline.fit()
    else this.timeline.draw()
    this.updateBounds()
    this.save()
    this.revealClip()
  }
  revealClip() {
    const list = $('clipList'), row = list.querySelector('.selected')
    if (row) {
      const offset = row.getBoundingClientRect().top-list.getBoundingClientRect().top
      if (offset+row.offsetHeight > list.clientHeight) list.scrollTop += offset + row.offsetHeight-list.clientHeight
      else if (offset<0) list.scrollTop += offset
    }
  }

  renderClips() {
    const list = $('clipList'), s = this.state
    $('count').textContent = s.clips.length
    $('addClip').disabled = s.clips.length>=500 || !this.duration
    const rows = document.createDocumentFragment()
    s.clips.forEach((clip,i) => {
      const row = document.createElement('div')
      row.className = 'clip-row'+(s.active===i?' selected':'')+(clip.banner?' with-spot':'')
      row.innerHTML = '<button class="clip-content">'+icon(clip.banner?'speaker':'scissors')+
        '<span class="meta"><strong>Фрагмент '+pad(i+1)+'</strong><small></small></span></button>'+
        '<span class="clip-duration"></span><button class="square small clip-menu" aria-label="Действия с фрагментом" title="Действия с фрагментом">'+icon('more')+'</button>'
      this.rowInfo(row,clip)
      row.querySelector('.clip-content').onclick = () => this.select(i)
      row.querySelector('.clip-menu').onclick = e => {
        const items = [['Показать на шкале','crop',()=>{this.select(i);this.timeline.fit()}]]
        items.push([clip.banner?'Настроить баннер':'Добавить баннер','speaker',()=>{
          if (i!==s.active) this.select(i)
          this.pauseEditor.open()
        }])
        if (s.clips.length<500) items.push(['Дублировать','copy',()=>{
          this.checkpoint()
          s.clips.splice(i+1,0,structuredClone(clip))
          this.select(i+1)
        }])
        if (s.clips.length>1) items.push(['Удалить','trash',()=>{
          this.checkpoint()
          s.clips.splice(i,1)
          this.select(s.active>i?s.active-1:s.active)
        },'danger'])
        this.dialogs.menu(e.currentTarget,items)
      }
      rows.append(row)
    })
    list.replaceChildren(rows)
  }
  rowInfo(row,clip) {
    row.classList.toggle('has-lower',!!clip.lower?.length)
    const length = clipLength(clip)
    const precise = clip.end-clip.start<1 && clip.end<3600
    row.querySelector('.clip-content').title = clip.banner ? 'С баннером '+clip.banner.name+' · '+time(length) : ''
    row.querySelector('small').textContent = time(clip.start,precise)+' — '+time(clip.end,precise)
    row.querySelector('small').title = time(clip.start)+' — '+time(clip.end)
    row.querySelector('.clip-duration').textContent = length<60 ? String(Math.round(length*10)/10).replace('.',',')+' с' : time(length,false)
    row.querySelector('.clip-duration').hidden = clip.end>=3600 || precise
  }
  addClip() {
    if (!this.clip || this.state.clips.length>=500) return
    this.checkpoint()
    const {start,end} = this.clip, pos = this.player.pos
    let at = end
    if (pos>=end+.02 && pos < this.duration-.1 || pos<start-.02) at = round(pos)
    if (at>this.duration-.1) at = pos>start && pos<this.duration-.1 ? round(pos) : 0
    const length = Math.max(.1,Math.min(end-start,this.duration-at))
    this.state.clips.push({start:at,end:Math.min(this.duration,at+length),lower:[]})
    this.select(this.state.clips.length-1)
  }
  jump(t) {
    this.player.seek(t)
    this.timeline.ensure(this.player.pos)
  }
  setBounds(start,end,key,keepPlaying=false) {
    if (!this.clip) return
    if (key==='end') end=clamp(end,start+.1,this.duration)
    else start=clamp(start,0,Math.max(0,end-.1))
    Object.assign(this.clip,{start,end})
    if (this.clip.banner) {
      this.clip.banner.at=clamp(this.clip.banner.at,0,end-start)
      keepPlaying=false
    }
    if (keepPlaying && this.player.playing) {
      this.player.stopAt = end
      this.player.syncBottom(true)
    } else this.player.seek(this.clip[key])
    this.updateBounds()
  }
  updateBounds() {
    this.captions.buttons()
    setTime($('start'),this.clip?.start || 0)
    setTime($('end'),this.clip?.end || 0)
    const row = $('clipList').querySelector('.selected')
    if (row && this.clip) this.rowInfo(row,this.clip)
    this.timeline.selection()
    this.timeline.drawStrips()
  }
  editTime(key) {
    const node = $(key)
    const t = seconds(node.value)
    const old = key==='current' ? this.player.pos : this.clip?.[key]
    if (old===undefined) return
    if (!Number.isFinite(t)) {
      setTime(node,old)
      return toast('Укажите секунды или время в формате 01:23.45.')
    }
    if (t===round(old)) return setTime(node,old)
    if (key==='current') return this.jump(t)
    this.checkpoint()
    this.markAt(key,t)
    this.timeline.ensure(this.player.pos)
    this.save()
  }
  mark(key) {
    if (!this.clip) return
    this.checkpoint()
    this.markAt(key,this.player.pos,key==='start')
    this.save()
  }
  markAt(key,value,keepPlaying=false) {
    const {start,end} = this.clip, length = end-start
    const pos = clamp(value,0,this.duration)
    if (key==='start') this.setBounds(pos,pos>=end-.09?Math.min(this.duration,pos+length):end,key,keepPlaying)
    else this.setBounds(pos<=start+.09?Math.max(0,pos-length):start,pos,key)
  }
  bindFiles() {
    $('sourcesToggle').onclick = () => {
      const folded = document.querySelector('.sources').classList.toggle('folded')
      $('sourcesToggle').setAttribute('aria-expanded',String(!folded))
      $('sourcesToggle').title = folded ? 'Развернуть исходники' : 'Свернуть исходники'
    }
    for (const button of all('[data-pick]')) button.onclick = () => this.pick(button.dataset.pick)
    for (const button of all('[data-path]')) button.onclick = async () => {
      if (this.busy||this.dialogs.active) return
      const key=button.dataset.path
      const item=await this.dialogs.fromDisk(key)
      if (item && key==='bottom') await this.queue.add([item],$('pathAppend').checked)
      else if (item) await this.replace(key,item)
    }
    for (const button of all('[data-remove]')) button.onclick = () => this.replace(button.dataset.remove,null)
    $('swap').onclick = () => this.swap()
    const clear = () => all('.drop-active').forEach(el => el.classList.remove('drop-active'))
    const zone = e => e.target.closest('[data-source],[data-pane],#lowerLane')
    window.addEventListener('dragover', e => {
      if (!e.dataTransfer.types.includes('Files')) return
      e.preventDefault()
      const el = zone(e)
      clear()
      e.dataTransfer.dropEffect = el?'copy':'none'
      if (el) el.classList.add('drop-active')
    })
    window.addEventListener('dragleave', e => { if (!e.relatedTarget) clear() })
    window.addEventListener('drop',async e => {
      e.preventDefault()
      clear()
      const el = zone(e), file = e.dataTransfer.files[0]
      if (!el || !file || this.busy || this.dialogs.active) return
      const onLane=el.id==='lowerLane'
      const key = onLane?'bottom':el.dataset.source || el.dataset.pane
      const onPreview=el.dataset.pane==='bottom' && this.clip
      const at=onLane?round(this.lower.timeAt(e.clientX)):onPreview?this.lower.cursor:null
      this.player.pause()
      const inputs=key==='bottom'?[...e.dataTransfer.files]:[file]
      if (inputs.reduce((sum,f)=>sum+f.size,0)>256*1024*1024) {
        const ok = await this.dialogs.confirm('Скопировать большой файл?',
          'При перетаскивании видео копируется в data\\imports. Для открытия без копии можно указать путь к файлу.', 'Копировать')
        if (!ok) return
      }
      if (key==='bottom') return this.queue.add(inputs,at!==null || this.queue.canAppend,at)
      const media = await this.dialogs.drop(file)
      if (media) await this.replace(key,media)
    })
  }
  bindSettings() {
    bindLayout(this)
    $('reset').onclick = () => {
      this.checkpoint()
      const s = this.state
      Object.assign(s,{split:45,blurStrength:55,contrast:0,ratio:'9:16',top:track(s.top.id,100), bottom:{...track(s.bottom.id,0),more:s.bottom.more}})
      this.settings()
      this.player.syncBottom(true)
      this.timeline.drawStrips()
      this.save()
      toast('Настройки сброшены')
    }
    for (const el of all('.inspector input[type=range]')) {
      el.onpointerdown = () => this.checkpoint()
      el.onkeydown = () => this.checkpoint()
      el.oninput = () => {
        const n = Number(el.value)
        if (el.id==='split') this.state.split=n
          else if (el.id==='blurStrength') this.state.blurStrength=n
        else if (el.id==='contrast') this.state.contrast=n
        else this.state[el.id.replace('Volume','')].volume=n
        this.settings()
        this.save()
      }
    }
    $('contrast').ondblclick = () => {
      $('contrast').value = 0
      $('contrast').oninput()
    }
    for (const button of all('[data-fit] button')) button.onclick = () => {
      this.checkpoint()
      this.state[button.parentElement.dataset.fit].fit = button.dataset.value
      this.settings()
      this.save()
    }
    for (const button of all('[data-mute]')) button.onclick = () => {
      this.checkpoint()
      const key = button.dataset.mute, t = this.state[key]
      if (t.volume) { this.volumeBeforeMute[key] = t.volume; t.volume = 0 }
      else t.volume = this.volumeBeforeMute[key]
      this.settings()
      this.save()
    }
  }

  bind() {
    this.bindFiles()
    this.bindSettings()
    $('addClip').onclick = () => this.addClip()
    $('setIn').onclick = () => this.mark('start')
    $('setOut').onclick = () => this.mark('end')
    for (const key of ['start','end','current']) {
      const field = $(key)
      field.onfocus = () => {this.player.pause();field.select()}
      field.onblur = () => this.editTime(key)
      field.onkeydown = e => {
        if (e.key==='Escape') field.value = time(key==='current'?this.player.pos:this.clip?.[key])
        if (e.key==='Enter'||e.key==='Escape') field.blur()
      }
    }
    const input = $('titleInput')
    $('rename').onclick = () => {
      input.value = this.state.title
      $('rename').hidden = true
      input.hidden = false
      input.focus()
      input.select()
    }
    input.onkeydown = e => {
      if (e.key==='Escape') input.value = this.state.title
      if (e.key==='Enter'||e.key==='Escape') input.blur()
    }
    input.onblur = () => {
      this.checkpoint()
      this.state.title = input.value.trim() || this.state.title
      $('projectName').textContent = this.state.title
      document.title = this.state.title + ' — ClipStudio'
      $('rename').hidden = false
      input.hidden = true
      this.save()
    }
    document.addEventListener('keydown', e => {
      if (document.querySelector('dialog[open]') || this.busy || e.altKey || e.target.matches('input:not([type=range]),select,textarea')) return
      if (this.lower.drag) {
        if (e.key==='Escape') this.lower.finish(true)
        return
      }
      if (e.ctrlKey || e.metaKey) {
        if (e.code==='KeyZ') { e.preventDefault();this.undo() }
        if (e.code==='KeyD' && this.clip && !isSolo(this.state)) {e.preventDefault();this.lower.duplicate()}
        return
      }
      if (this.clip && ['Delete','KeyS'].includes(e.code)) {
        e.preventDefault()
        if (isSolo(this.state)) {
          if (e.code==='KeyS') $('cutHere').click()
          return
        }
        if (e.code==='Delete') this.lower.remove()
        else this.lower.split()
        return
      }
      if (e.target.type==='range' && e.code.startsWith('Arrow')) return
      if (e.code==='Space' && e.target.matches('button:focus-visible') && !e.target.matches('#play,#fullPlay')) return
      const handlers = {
        Space:()=>this.player.toggle(),
        KeyB:()=>this.pauseEditor.open(),
        KeyC:()=>this.captions.open(),
        KeyT:()=>this.captions.open('text'),
        KeyG:()=>{
          if (this.player.inPause) this.player.seek(this.player.pos)
          $('current').focus()
          $('current').select()
        },
        Home:()=>this.jump(this.clip.start), End:()=>this.jump(this.clip.end),
        KeyI:()=>this.mark('start'),KeyO:()=>this.mark('end'),
        ArrowLeft:()=>this.player.step(-1,e.shiftKey),
        ArrowRight:()=>this.player.step(1,e.shiftKey),
        KeyF:()=>this.player.fullscreen(),
        Slash:()=>$('shortcuts').click()
      }
      if (handlers[e.code] && (this.clip || e.code==='Slash')) {
        e.preventDefault()
        handlers[e.code]()
      }
    })
  }
}

icons()
const studio = new Studio()
studio.boot().catch(e => studio.dialogs.done('Ошибка запуска',e.message))
