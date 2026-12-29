import { $,all,api,clamp,time,pad,wait,projectDimensions,isSolo,nativeSize,toast,makeClips,youtubeTime } from './core.js'
import { icon } from './icons.js'
import { clipLength, forExport } from './placement.js'
import { compileCaptions, compileTexts } from './words.js'
import { recutLower } from './lower.js'
import { bindSeries } from './series.js'

function open(dialog) {
  const err = dialog.querySelector('.error')
  if (err) err.hidden = true
  if (!dialog.open) dialog.showModal()
}
function showError(dialog,message) {
  const error = dialog.querySelector('.error')
  if (!error) return toast(message)
  error.hidden = false
  error.textContent = message
}

export class Dialogs {
  constructor(app) {
    this.app = app
    this.progress = $('progressDialog')
    this.active = false
    this.bind()
  }
  confirm(title, text, action='Продолжить') {
    this.app.player.pause()
    const dialog = $('confirmDialog')
    $('confirmTitle').textContent = title
    $('confirmText').textContent = text
    $('confirmAction').textContent = action
    return new Promise(resolve => {
      let ok = false
      $('confirmAction').onclick = () => {ok=true;dialog.close()}
      dialog.onclose = () => resolve(ok)
      open(dialog)
    })
  }
  fromDisk(key) {
    const dialog=$('pathDialog'),form=$('pathForm'),field=$('diskPath')
    const label={top:'Верхнее видео',bottom:'Нижнее видео',spot:'Баннер'}[key]
    this.app.player.pause()
    $('pathLabel').textContent=label+' · путь к файлу'
    $('pathAppendRow').hidden=key!=='bottom'||!this.app.media.bottom
    $('pathAppend').checked=key==='bottom' && this.app.queue.canAppend
    field.value=''
    const submit=form.querySelector('button[type=submit]')
    submit.disabled=false
    return new Promise(resolve=>{
      let item=null
      dialog.onclose=()=>{form.onsubmit=null;resolve(item)}
      form.onsubmit=async e=>{
        e.preventDefault()
        if (submit.disabled) return
        submit.disabled=true
        try {
          const video=await api.request('path',{path:field.value})
          if (dialog.open) {item=video;dialog.close()}
        } catch (error) {showError(dialog,error.message)}
        finally {submit.disabled=false}
      }
      open(dialog)
      field.focus()
    })
  }
  async recentDownloads() {
    $('recentFiles').hidden=true
    $('recentList').replaceChildren()
    try {
      const recent=await api.request('downloads')
      if (!$('youtubeDialog').open) return
      for (const m of recent) {
        const entry=document.createElement('div')
        entry.className='recent-entry'
        const row=document.createElement('button')
        row.type='button'
        row.innerHTML=icon('video')+'<span class="meta"><strong></strong><small></small></span>'
        row.querySelector('strong').textContent=m.name
        row.querySelector('small').textContent=time(m.duration,false)+' · '+m.width+' × '+m.height+' · '+Math.round(m.fps)+' кадр/с'
        row.title=m.name
        row.onclick=async ()=>{
          row.disabled=true
          try {
            const item=await api.request('info',{id:m.id})
            $('youtubeDialog').close()
            await this.openVideo(item)
          } catch (e) {showError($('youtubeDialog'),e.message)}
          finally {row.disabled=false}
        }
        const save=document.createElement('a')
        save.className='square'
        save.href='/media/'+encodeURIComponent(m.id)
        save.download=m.name
        save.title='Сохранить копию видео'
        save.setAttribute('aria-label','Сохранить копию '+m.name)
        save.innerHTML=icon('download')
        entry.append(row,save)
        $('recentList').append(entry)
      }
      $('recentFiles').hidden=recent.length===0
    } catch { /* Link entry still works on older local servers. */ }
  }
  async openVideo(item,at=0) {
    if (item.id===this.app.media.top?.id) {
      this.app.jump(at||this.app.clip?.start||0)
      return
    }
    await this.app.replace('top',item,at)
  }
  async download() {
    const dialog=$('youtubeDialog')
    const submit=$('urlForm').querySelector('[type=submit]')
    const request={url:$('url').value.trim(),quality:Number($('youtubeQuality').value)}
    if (!request.url||submit.disabled) return
    submit.disabled=true
    try {
      const job=await api.request('youtube',request)
      this.lastDownload=request
      dialog.close()
      const item=await this.follow(job)
      if (item) {
        this.lastDownload=null
        $('url').value=''
        await this.openVideo(item,youtubeTime(request.url))
      }
    } catch (err) {
      if (!dialog.open) open(dialog)
      showError(dialog,err.message)
    } finally {submit.disabled=false}
  }
  hideMenu() {
    $('menu').hidden = true
    if (this.anchor) this.anchor.setAttribute('aria-expanded',false)
    this.anchor = null
  }
  menu(button, items) {
    const menu = $('menu')
    const visible = button === this.anchor
    this.hideMenu()
    if (visible) return
    this.anchor = button
    menu.classList.toggle('lower-menu',button.id==='lowerInsert')
    button.setAttribute('aria-expanded',true)
    menu.replaceChildren()
    for (const [label,ico,action,style] of items) {
      const row = document.createElement('button')
      row.className = style || ''
      row.innerHTML = icon(ico)
      row.append(document.createTextNode(label))
      row.onclick = () => { this.hideMenu(); action() }
      menu.append(row)
    }
    const bounds = button.getBoundingClientRect()
    menu.hidden = false
    const above = bounds.bottom+menu.offsetHeight+12 > innerHeight
    const left = ['ratioButton','lowerInsert'].includes(button.id) ? bounds.left : bounds.right-menu.offsetWidth
    Object.assign(menu.style,{
      top:clamp(above ? bounds.top-menu.offsetHeight-6 : bounds.bottom+6,8,innerHeight-menu.offsetHeight-8)+'px',
      left:clamp(left,8,innerWidth-menu.offsetWidth-8)+'px'
    })
  }
  begin(title,label) {
    this.active = true
    $('retryDownload').hidden = true
    $('jobTitle').textContent = title
    $('progressBody').hidden = false
    $('jobMessage').textContent = label
    $('percent').textContent = ''
    $('progress').value = 0
    $('jobResult').replaceChildren()
    $('openResult').hidden = $('jobDone').hidden = this.progress.querySelector('[data-close]').hidden = true
    $('cancel').hidden = $('cancel').disabled = false
    this.progress.oncancel = e => { if (this.active) e.preventDefault() }
    open(this.progress)
  }
  percent(val) {
    $('progress').value = val
    $('percent').textContent = Math.floor(val) + '%'
  }
  done(title,message,files=[]) {
    this.active = false
    open(this.progress)
    $('retryDownload').hidden = true
    $('jobTitle').textContent = title
    $('progressBody').hidden = $('cancel').hidden = true
    $('jobResult').textContent = message
    $('jobDone').hidden = this.progress.querySelector('[data-close]').hidden = false
    $('openResult').hidden = !files.length
    for (const file of files) {
      const a = document.createElement('a')
      a.href = '/export/' + encodeURIComponent(file)
      a.target = '_blank'
      a.className = 'job-file'
      a.rel = 'noopener'
      a.innerHTML = icon('play') + '<span></span>'
      a.lastChild.textContent = file
      a.title = 'Смотреть ' + file
      $('jobResult').append(a)
    }
    $('jobDone').focus()
  }
  async drop(file,position='') {
    const controller = new AbortController()
    this.begin('Добавляем видео'+(position?' · '+position:''),'Копируем файл локально…')
    $('cancel').onclick = () => controller.abort()
    try {
      await api.init()
      if (controller.signal.aborted) { this.progress.close();return null }
      const item = await api.drop(file, percent => {
        this.percent(percent)
        if (percent >= 100) $('jobMessage').textContent = 'Проверяем файл…'
      },controller.signal)
      this.progress.close()
      return item
    } catch (e) {
      this.done('Файл не добавлен',e.message)
      return null
    } finally { this.active = false }
  }
  async follow(job,series=null) {
    const title = series?.title || {generate:'Создание анимации',render:'Экспорт видео',youtube:'Загрузка с YouTube',preview:'Предпросмотр',speech:'Распознаём речь на этом ПК'}[job.kind]
    this.begin(title,job.message)
    $('cancel').onclick = async () => {
      $('cancel').disabled = true
      try { await api.request('cancel',{id:job.id}) }
      catch (e) { $('cancel').disabled = false; $('jobMessage').textContent = e.message }
    }
    try {
      while (job.status === 'running') {
        $('jobMessage').textContent = job.message
        const skip=series?.uploadShare||0
        this.percent(series ? (series.index*100+skip*100+(1-skip)*job.progress)/series.total : job.progress)
        await wait(380)
        job = await api.request('job/' + job.id)
      }
      if (series) return job
      if (job.status === 'error') {
        this.done('Не удалось завершить',job.message,job.files)
        $('retryDownload').hidden=job.kind!=='youtube'||!this.lastDownload
        return null
      }
      if (job.status === 'cancelled') {
        if (job.files.length) this.done('Рендер остановлен','Уже готовые файлы сохранены.',job.files)
        else this.progress.close()
        return null
      }
      if (job.kind === 'render') {
        this.done('Экспорт завершён',job.files.length === 1 ? 'Ролик сохранён в папке exports.' :
          'В папке exports сохранено файлов: ' + job.files.length + '.',job.files)
      } else this.progress.close()
      return job.result
    } catch (e) {
      if (series) throw e
      this.done('Нет связи с редактором',e.message)
      return null
    } finally { this.active = false }
  }
  chosen() {
    if (this.variants) return this.variants.map((clip,i)=>({...clip,number:i+1}))
    const state = this.app.state
    return state.clips.map((clip,i) => ({...clip,number:i+1})).filter(c => $('which').value==='all' || c.number===state.active+1)
  }
  exportSummary() {
    const clips = this.chosen()
    const dur = clips.reduce((sum,c)=>sum+clipLength(c),0)
    const count = clips.filter(c=>c.banner).length
    $('exportInfo').textContent = (this.app.state.layout==='original'?'Исходный':this.app.state.ratio)+'  ·  '+time(dur)+'  ·  '+(clips.length>1 ? 'Файлов: '+clips.length : '1 файл')
    $('exportCodec').textContent = 'MP4 · H.264'+(count?'  ·  '+(clips.length===1?'С баннером':'С баннером '+count+' из '+clips.length):'')
  }
  showExport(variants=null) {
    const app = this.app, s = app.state
    if (!app.media.top || !app.clip) return toast('Сначала добавьте верхнее видео.')
    app.player.pause()
    this.variants = variants
    $('exportTitle').textContent = variants ? s.title+' · Варианты' : s.title
    $('exportPath').textContent = app.session.folder
    $('exportPath').title = app.session.folder
    $('quality').replaceChildren()
    const native=s.layout==='original' && nativeSize(app.media.top) ? app.media.top.width : null
    for (const w of new Set([native,1080,720,540].filter(Boolean))) {
      const dims = projectDimensions(app,w)
      $('quality').add(new Option(w+' × '+dims.height+(w===native?' · Исходное':''),w))
    }
    $('quality').value = native && s.nativeOutput!==false ? native : s.width
    $('fps').value = s.fps
    $('which').replaceChildren(new Option('Фрагмент '+pad(s.active+1),'one'),new Option('Все по отдельности ('+s.clips.length+')','all'))
    $('which').value = s.clips.length>1 ? 'all' : 'one'
    $('whichWrap').hidden = !!variants || s.clips.length < 2
    app.player.poster()
    this.exportSummary()
    open($('exportDialog'))
  }
  splitInfo() {
    const n = Number($('clipLength').value)
    const clips = makeClips(this.app.duration,n)
    const tooMany = clips.length>500
    $('splitSummary').textContent = tooMany ? 'Больше 500 фрагментов. Увеличьте длительность.' :
      'Весь исходник (' + time(this.app.duration,false) + ') будет разделён на фрагменты. Получится: ' + clips.length +
      (isSolo(this.app.state)?'. ':'. Нижние ролики останутся на своих местах. ')+'Текущие фрагменты, надписи и баннеры будут заменены.'
    $('splitForm').querySelector('[type=submit]').disabled = !clips.length || tooMany
    return clips
  }

  bind() {
    const app = this.app
    bindSeries(app,this)
    for (const button of all('[data-close]')) button.onclick = () => button.closest('dialog').close()
    for (const button of all('[data-folder]')) button.onclick = () => api.request('folder',{}).catch(e=>toast(e.message))
    for (const dialog of all('dialog')) {
      dialog.onpointerdown = e => {
        if (dialog === this.progress && this.active || e.target !== dialog) return
        const rect = dialog.getBoundingClientRect()
        if (e.clientX<rect.left || e.clientX>rect.right || e.clientY<rect.top || e.clientY>rect.bottom) dialog.close()
      }
    }
    document.addEventListener('pointerdown', e => {
      if (!this.anchor?.contains(e.target) && !$('menu').contains(e.target)) this.hideMenu()
    })
    document.addEventListener('keydown', e => { if (e.key==='Escape') this.hideMenu() })
    window.addEventListener('resize',()=>this.hideMenu())
    document.addEventListener('scroll',e=>{if (e.target!==$('menu')) this.hideMenu()},true)
    $('shortcuts').onclick = () => {app.player.pause();open($('helpDialog'))}
    $('loadDemos').onclick = () => { $('helpDialog').close(); app.demos() }
    $('ratioButton').onclick = e => {
      this.menu(e.currentTarget,(isSolo(app.state)?['9:16','4:5','1:1','16:9']:['9:16','4:5','1:1']).map(ratio => [
        ratio, app.state.ratio===ratio?'check':'origin', () => {
          app.checkpoint()
          app.state.ratio = ratio
          app.settings()
          app.save()
        }, app.state.ratio===ratio?'selected':''
      ]))
    }
    $('export').onclick = () => this.showExport()
    $('which').onchange = () => this.exportSummary()
    $('exportForm').onsubmit = async e => {
      e.preventDefault()
      const s = app.state
      const width=Number($('quality').value)
      if (s.layout==='original') s.nativeOutput=width===app.media.top.width
      if ([540,720,1080].includes(width)) s.width=width
      s.fps = Number($('fps').value)
      const dims = projectDimensions(app,width)
      app.player.layout()
      app.save()
      const button = e.submitter || e.target.querySelector('[type=submit]')
      button.disabled = true
      try {
        const selected=this.chosen()
        if (!isSolo(s) && (!app.session.manualLower || !s.bottom.id && !app.session.emptyLower)) {
          app.session=await api.init()
          if (!app.session.manualLower || !s.bottom.id && !app.session.emptyLower)
            throw new Error('Обновите приложение для экспорта нижней дорожки. Выйдите из ClipStudio через значок у часов, снова запустите Start.cmd и обновите вкладку.')
        }
        const solo=isSolo(s)
        const job = await api.request('render', {...s,width,bottom:solo?null:s.bottom,captions:compileCaptions(s.captions,dims,selected),
          clips:selected.map(c=>({...forExport(solo?{...c,lower:[]}:c,dims),texts:compileTexts(c,dims)}))})
        $('exportDialog').close()
        await this.follow(job)
      } catch(err) { showError($('exportDialog'),err.message) }
      finally { button.disabled = false }
    }
    $('youtube').onclick = () => {
      app.player.pause()
      open($('youtubeDialog'))
      this.recentDownloads()
      $('url').focus()
      $('url').select()
    }
    $('urlForm').onsubmit = e => {
      e.preventDefault()
      this.download()
    }
    $('retryDownload').onclick=()=>{
      if (!this.lastDownload) return
      this.progress.close()
      $('url').value=this.lastDownload.url
      $('youtubeQuality').value=this.lastDownload.quality
      this.download()
    }
    $('splitClips').onclick = () => {
      if (!app.duration) return
      app.player.pause()
      $('clipLength').value = Math.max(1,Math.min(30,Math.floor(app.duration/3)),Math.ceil(app.duration/500))
      this.splitInfo()
      open($('splitDialog'))
      $('clipLength').select()
    }
    $('clipLength').oninput = () => this.splitInfo()
    $('splitForm').onsubmit = e => {
      e.preventDefault()
      const clips = this.splitInfo()
      if (clips.length && clips.length<=500) {
        if (!recutLower(app.state.clips,clips)) {
          $('splitSummary').textContent='В одном из фрагментов больше 500 нижних отрезков. Уменьшите длительность фрагмента.'
          return
        }
        app.checkpoint()
        app.state.clips = clips
        app.select(0,true)
        $('splitDialog').close()
      }
    }
  }
}
