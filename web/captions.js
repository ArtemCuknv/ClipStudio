import { $, api, clamp, round, time, seconds, setTime, rangeFill, dimensions, toast, pad } from './core.js'
import { icon } from './icons.js'
import { WordPalette, titleWords } from './palette.js'
import { wordColor, tokensOf, alignColors } from './words.js'
import { clipLength } from './placement.js'
import { defaultsCC, elapsed, locationAt, intersects, phrase, lineAt, currentWord, editLine, groupWords, sliceLine,
  replaceRanges, regroup, parseSubtitles, toSrt, layoutLine, layoutText } from './words.js'

function setSlider(id,n) {
  $(id).value=n
  $(id+'Out').textContent=(Math.round(n*10)/10).toString().replace('.',',')+'%'
  rangeFill($(id))
}
function newText(start,length,index) {
  return {text:'Новый текст',start,end:Math.min(length,start+3),x:50,y:25+index%4*13,
    size:7,color:'#ffffff',outline:true}
}
function normalizeTexts(list,length) {
  return list.map(t=>({...t,start:Math.min(t.start,Math.max(0,length-.1)),end:Math.min(length,t.end)}))
}
function stripUnused(list) {
  return list.filter(t=>t.text.trim() && t.start<t.end)
}

export class CaptionEditor {
  constructor(app) {
    this.app=app
    this.dialog=$('captionDialog')
    this.active=null
    this.idx=-1
    this.rows=new Map()
    this.palette=new WordPalette(this)
    this.bind()
    this.player.observer.observe($('captionStage'))
  }
  get player() {return this.app.player}
  get state() {return this.app.state}
  get clip() {return this.app.clip}
  get cc() {return this.active?.cc || this.state.captions}
  get texts() {return this.active?.texts || this.clip?.texts || []}
  get selected() {return this.texts[this.idx]}
  get length() {return this.clip?clipLength(this.clip):0}
  get now() {return this.clip?elapsed(this.clip,this.player):0}
  get dims() {return dimensions(this.state.width,this.state.ratio,this.state.split)}
  hint(message,warning=false) {
    $('ccHint').classList.toggle('warning',warning)
    $('ccHint').textContent=message
  }
  standardHint() {
    this.hint(this.tab==='text'?'Надписи сохраняются в выбранном фрагменте.':
      'Время у фраз указано по исходнику. Нажмите ▶ для перехода.')
  }
  open(tab='cc') {
    if (this.app.busy || this.app.dialogs.active || !this.clip || this.dialog.open) return
    this.player.pause()
    this.active={
      cc:structuredClone(this.state.captions || defaultsCC(this.state.split)),
      texts:normalizeTexts(structuredClone(this.clip.texts||[]),this.length)
    }
    if (this.now<0 || this.now>=this.length-.001) this.player.seek(this.clip.start)
    $('ccSeek').max=this.length
    $('ccDuration').textContent='/ '+time(this.length)
    $('ccFragment').textContent='Фрагмент '+pad(this.state.active+1)+' · '+time(this.clip.start)+' — '+time(this.clip.end)
    $('ccScope').value='clip'
    $('captionStage').append($('frame'))
    this.idx=this.texts.findIndex(t=>t.start<=this.now && t.end>this.now)
    if (this.idx<0 && this.texts.length) this.idx=0
    this.currentRow=null
    this.tab=tab
    this.dialog.showModal()
    this.controls()
    this.list()
    this.setTab(tab)
    this.player.layout()
    if (tab==='text' && !this.texts.length) this.addText()
    else if (tab==='text') this.selectText(this.idx,true)
    else $('ccGenerate').focus()
  }
  finish(save=false) {
    if (!this.active) return
    this.player.pause()
    if (save) {
      this.app.checkpoint()
      this.state.captions=this.cc
      this.clip.texts=stripUnused(this.texts)
      this.app.save()
    }
    this.active=null
    this.idx=-1
    this.rows.clear()
    $('ccList').replaceChildren()
    $('stage').insertBefore($('frame'),$('fullPlay'))
    if (this.dialog.open) this.dialog.close()
    this.player.layout()
    this.app.timeline.ensure(this.player.pos)
    this.buttons()
  }
  buttons() {
    $('ccButton').disabled=$('textButton').disabled=!this.clip
    $('ccButton').classList.toggle('set',!!(this.cc?.enabled && this.cc.lines.some(l=>this.clip&&intersects(l,this.clip))))
    $('textButton').classList.toggle('set',!!this.texts.length)
  }
  setTab(tab) {
    this.tab=tab
    $('inkPanel').hidden=true
    $('ccPanel').hidden=tab!=='cc'
    $('textPanel').hidden=tab!=='text'
    $('ccTab').setAttribute('aria-pressed',String(tab==='cc'))
    $('textTab').setAttribute('aria-pressed',String(tab==='text'))
    this.standardHint()
    if (tab==='text') this.textControls()
    this.regions()
    this.paint()
  }
  seek(t) {
    if (!Number.isFinite(t) || !this.active) return
    const p=this.player, target=locationAt(this.clip,t)
    if (target.insert!=null) {
      if (!p.inPause) p.previewInsert()
      else p.pause()
      p.scrubInsert(target.insert)
    } else {
      p.seek(target.pos)
      if (target.passed && !p.passed) {
        p.passed=true
        p.syncBottom(true)
        p.indicator()
      }
    }
  }
  step(direction) {
    const fps=this.state.fps
    const n=this.now*fps
    const frame=direction>0?Math.floor(n+.0006)+1:Math.ceil(n-.0006)-1
    this.seek(frame/fps)
  }
  // Same wrapping and font metrics here and in the FFmpeg request.
  paint() {
    const cc=this.cc, p=this.player, sub=$('subtitleLayer')
    const sourceTime=Math.round(p.pos*100000)/100000
    const line=cc?.enabled && !p.inPause ? lineAt(cc.lines,sourceTime) : null
    const dims=this.dims, frameWidth=$('frame').clientWidth
    const scale=frameWidth/dims.width
    const word=line?currentWord(line,sourceTime):-1
    const sig=line?[word,frameWidth,cc.size,cc.color,cc.baseColor,cc.y,cc.upper,phrase(line),
      ...line.words.map(w=>wordColor(w,cc,false)+(w.highlight?'*':''))].join('|'):''
    if (this.lineSig!==sig || this.lastLine!==line) {
      this.lineSig=sig
      this.lastLine=line
      sub.hidden=!line
      sub.replaceChildren()
      if (line) {
        const layout=layoutLine(line,cc,dims)
        sub.style.fontSize=layout.font*scale+'px'
        const pad=layout.font*(layout.breakAt?1.22:.65)*100/dims.height
        sub.style.top=clamp(cc.y,pad,100-pad)+'%'
        layout.words.forEach((w,i)=>{
          if (i) sub.append(i===layout.breakAt?'\n':' ')
          const node=document.createElement('span')
          node.textContent=w.text
          node.style.color=wordColor(w,cc,word===i)
          sub.append(node)
        })
      }
    }
    const root=$('textLayer'), t=this.now, list=this.texts
    while (root.childElementCount>list.length) root.lastElementChild.remove()
    list.forEach((value,i)=>{
      let el=root.children[i]
      if (!el) {
        el=document.createElement('div')
        el.className='frame-print'
        el.onpointerdown=e=>this.dragText(e,i)
        root.append(el)
      }
      el.hidden=t<value.start || t>=Math.min(value.end,this.length) || !value.text.trim()
      if (el.hidden) return
      el.classList.toggle('editing',!!this.active && this.tab==='text' && this.idx===i)
      const key=[value.x,value.y,value.size,value.color,value.colors,value.outline,frameWidth,dims.height,value.text].join('|')
      if (el.drawn===key) return
      el.drawn=key
      const l=layoutText(value,dims)
      titleWords(el,l.rows,l.colors)
      el.classList.toggle('outlined',value.outline)
      Object.assign(el.style,{left:l.x+'%',top:l.y+'%',fontSize:l.font*scale+'px',color:l.color})
    })
    if (!this.active) return
    this.updatePlay()
    $('ccSeek').value=clamp(t,0,this.length)
    rangeFill($('ccSeek'))
    setTime($('ccClock'),t)
    const row=this.rows.get(line)
    if (row!==this.currentRow) {
      this.currentRow?.classList.remove('now')
      this.currentRow=row
      row?.classList.add('now')
      if (row && this.tab==='cc' && !document.activeElement?.closest('#ccList') && $('ccList').clientHeight<$('ccList').scrollHeight)
        row.scrollIntoView({block:'nearest'})
    }
  }
  updatePlay() {
    if (!this.active || $('ccPlay').dataset.playing===String(this.player.playing)) return
    $('ccPlay').dataset.playing=String(this.player.playing)
    $('ccPlay').innerHTML=icon(this.player.playing?'pause':'play')
  }
  regions() {
    const f=document.createDocumentFragment(), b=this.clip.banner
    const add=(start,end,name='')=>{
      if (end<=start) return
      const el=document.createElement('b')
      el.className=name
      el.style.left=start*100/this.length+'%'
      el.style.width=(end-start)*100/this.length+'%'
      f.append(el)
    }
    if (b) add(b.at,b.at+b.duration,'spot')
    if (this.tab==='cc') {
      for (const l of this.cc.lines) {
        if (!intersects(l,this.clip)) continue
        const a=Math.max(0,l.start-this.clip.start)
        const z=Math.min(l.end,this.clip.end)-this.clip.start
        if (!b) add(a,z)
        else {add(a,Math.min(z,b.at));add(Math.max(a,b.at)+b.duration,z+b.duration)}
      }
    } else this.texts.forEach((item,i)=>add(item.start,item.end,this.idx===i?'active':''))
    $('ccRegions').replaceChildren(f)
  }
  controls() {
    const c=this.cc
    $('ccLanguage').value=c.language
    $('ccUpper').checked=c.upper
    $('ccEnabled').checked=c.enabled
    $('ccColor').value=c.color
    $('ccBase').value=c.baseColor||'#ffffff'
    $('ccCount').value=c.count
    setSlider('ccSize',c.size)
    setSlider('ccY',c.y)
  }
  // Reuse the saved word times on corrections. Recalculate only if the
  // number of words changes or the user moves a boundary.
  list() {
    const f=document.createDocumentFragment()
    this.rows.clear()
    const lines=this.cc.lines, visible=lines.filter(l=>intersects(l,this.clip))
    $('ccTotal').textContent='Фраз во фрагменте · '+visible.length
    $('ccFull').disabled=!lines.length
    $('ccSrt').disabled=!visible.length
    $('ccInk').disabled=!visible.length
    if (!visible.length) {
      const empty=document.createElement('div')
      empty.className='cc-empty'
      empty.innerHTML=icon('cc')+'<b>Здесь появятся фразы</b>Распознайте речь верхнего видео на этом ПК, откройте SRT или добавьте фразу вручную.'
      f.append(empty)
    }
    for (const l of visible) {
      const row=document.createElement('div')
      row.className='cc-row'
      row.innerHTML='<button class="square small" aria-label="Перейти к фразе" title="Перейти к фразе">'+icon('play')+'</button>'+
        '<div class="cc-pair"><input aria-label="Начало в исходнике" spellcheck="false"> – <input aria-label="Конец в исходнике" spellcheck="false"></div>'+
        '<input class="cc-words" aria-label="Фраза" maxlength="400">'+
        '<button class="square small cc-palette" aria-label="Цвет слов в этой фразе" title="Цвет слов в этой фразе">'+icon('palette')+'</button>'+
        '<button class="square small" aria-label="Удалить фразу" title="Удалить фразу">'+icon('trash')+'</button>'
      const [a,b,field]=row.querySelectorAll('input')
      const reset=()=>{
        a.value=time(l.start)
        b.value=time(l.end)
        for (const el of [a,b]) el.classList.toggle('long',el.value.length>8)
      }
      reset()
      field.value=phrase(l)
      const jump=()=>this.player.seek(clamp(l.start,this.clip.start,this.clip.end))
      row.firstElementChild.onclick=jump
      const palette=row.querySelector('.cc-palette')
      palette.classList.toggle('has-color',l.words.some(w=>w.color))
      palette.onclick=()=>this.palette.open(l)
      row.lastElementChild.onclick=()=>{
        this.cc.lines=this.cc.lines.filter(v=>v!==l)
        this.list()
      }
      for (const el of [a,b,field]) {
        el.onfocus=()=>{this.player.pause();if (el!==field) el.select()}
        el.onkeydown=e=>{if (e.key==='Enter') el.blur()}
      }
      let original
      field.onfocus=()=>{
        original=structuredClone(l)
        if (lineAt(lines,this.player.pos)!==l || this.player.inPause) jump()
        else this.player.pause()
      }
      field.oninput=()=>{
        const edited=editLine(field.value,l.start,l.end,original||l)
        if (edited) {
          l.words=edited.words
          palette.classList.toggle('has-color',l.words.some(w=>w.color))
          this.paint()
        }
      }
      field.onblur=()=>{field.value=phrase(l)}
      a.onchange=b.onchange=()=>{
        const i=lines.indexOf(l)
        const start=seconds(a.value), end=Math.min(this.app.duration,seconds(b.value))
        if (!(start>=0 && end>start && start>=(lines[i-1]?.end||0)-.00001 && end<=(lines[i+1]?.start||this.app.duration)+.00001)) {
          reset()
          return this.hint('Проверьте начало и конец фразы. Фразы не должны пересекаться.',true)
        }
        Object.assign(l,editLine(field.value,start,end,l))
        reset()
        this.regions()
        if (!intersects(l,this.clip)) this.list()
        else jump()
      }
      f.append(row)
      this.rows.set(l,row)
    }
    $('ccList').replaceChildren(f)
    this.regions()
    this.paint()
  }
  addLine() {
    this.player.pause()
    const lines=this.cc.lines
    const start=clamp(round(this.player.pos),this.clip.start,Math.max(this.clip.start,this.clip.end-.05))
    const old=lineAt(lines,start)
    const end=Math.min(this.clip.end,old?.end??(lines.find(l=>l.start>start)?.start||Infinity),start+1.6)
    if (old && start-old.start<.04 || end-start<.04)
      return this.hint('Сдвиньте курсор внутрь фразы для разделения или на свободное место.',true)
    let line
    if (old) {
      const points=old.words.slice(1).map(w=>w.at).filter(t=>t-old.start>=.04 && old.end-t>=.04)
      const at=points.length?points.reduce((best,t)=>Math.abs(t-start)<Math.abs(best-start)?t:best):start
      line=points.length?sliceLine(old,at,old.end):editLine('Новая фраза',at,old.end)
      this.cc.lines=replaceRanges(lines,[{start:at,end:old.end}],[line])
      this.hint('Фраза разделена. Можно исправить вторую часть.')
    } else {
      line=editLine('Новая фраза',start,end)
      lines.push(line)
      lines.sort((a,b)=>a.start-b.start)
    }
    this.cc.enabled=true
    $('ccEnabled').checked=true
    this.player.seek(Math.max(this.clip.start,line.start))
    this.list()
    this.rows.get(line)?.querySelector('.cc-words').select()
  }
  async generate(scope=$('ccScope').value,language=$('ccLanguage').value) {
    if (!this.clip || this.app.dialogs.active) return
    this.player.pause()
    const ranges=scope==='source'?[{start:0,end:this.app.duration}]:
      (scope==='clip'?[this.clip]:this.state.clips).map(({start,end})=>({start,end}))
    if (this.cc?.lines.some(l=>ranges.some(r=>intersects(l,r))) &&
      !await this.app.dialogs.confirm('Распознать ещё раз?','В выбранном промежутке фразы и их правки будут заменены.','Распознать')) return
    try {
      const job=await api.request('speech',{id:this.state.top.id,language,ranges})
      const res=await this.app.dialogs.follow(job)
      if (res) this.accept(res)
    } catch (e) {
      if (this.active) this.hint(e.message,true)
      else toast(e.message,5500)
    }
  }
  accept(result) {
    if (result.id!==this.state.top.id) return
    const c=this.cc || defaultsCC(this.state.split)
    const incoming=groupWords(result.words,c.count,result.ranges)
    if (!incoming.length) {
      const msg='Речь не найдена. Проверьте язык и выбранный участок.'
      return this.active?this.hint(msg,true):toast(msg,5000)
    }
    if (!this.active) this.app.checkpoint()
    c.lines=replaceRanges(c.lines,result.ranges,incoming)
    c.enabled=true
    c.language=result.language
    const msg='Распознано фраз: '+incoming.length+'. Текст можно исправить вручную.'
    if (this.active) {
      this.controls()
      this.list()
      this.hint(msg)
      const first=incoming.find(l=>intersects(l,this.clip))
      if (first) this.player.seek(Math.max(first.start,this.clip.start))
    } else {
      this.state.captions=c
      this.buttons()
      this.paint()
      this.app.save()
      toast(msg,4500)
    }
  }
  async importFile(file) {
    if (!file) return
    try {
      if (file.size>3000000) throw Error('Файл субтитров слишком большой.')
      const lines=parseSubtitles(await file.text(),this.app.duration)
      if (this.cc.lines.length && !await this.app.dialogs.confirm('Заменить субтитры?',
        'Текущие фразы во всём исходнике будут заменены фразами из файла.','Заменить')) return
      this.cc.lines=lines
      this.cc.enabled=true
      this.controls()
      this.list()
      this.hint('Загружено фраз: '+lines.length+'. Время слов распределено по длине текста.')
    } catch(e) {this.hint(e.message,true)}
  }
  download(full) {
    const clip=full?{start:0,end:this.app.duration}:this.clip
    const data=new Blob(['\ufeff',toSrt(this.cc.lines,clip)],{type:'text/plain;charset=utf-8'})
    const link=document.createElement('a')
    link.href=URL.createObjectURL(data)
    link.download=(this.app.media.top.name.replace(/\.[a-z0-9]+$/i,'')+(full?'':' — '+pad(this.state.active+1))+'.srt')
    link.click()
    setTimeout(()=>URL.revokeObjectURL(link.href),5000)
  }
  textControls() {
    const t=this.selected, select=$('textSelect')
    select.replaceChildren()
    if (!this.texts.length) select.add(new Option('Нет надписей',''))
    this.texts.forEach((v,i)=>select.add(new Option(this.label(v,i),i)))
    select.disabled=$('textCopy').disabled=$('textDelete').disabled=!t
    $('textAdd').disabled=this.texts.length>=500
    $('textControls').hidden=!t
    $('textEmpty').hidden=!!t
    if (!t) return
    select.value=this.idx
    $('textValue').value=t.text
    $('textColor').value=t.color
    $('textOutline').checked=t.outline
    this.textPositions()
    this.textTimes()
  }
  label(t,i) {return (i+1)+'. '+(t.text.trim().replace(/\s+/g,' ').slice(0,40)||'Без текста')}
  textPositions() {
    if (!this.selected) return
    const l=layoutText(this.selected,this.dims)
    setSlider('textX',l.x)
    setSlider('textY',l.y)
    setSlider('textSize',this.selected.size)
  }
  textTimes() {
    const t=this.selected
    $('textStart').value=time(t.start)
    $('textEnd').value=time(t.end)
    this.regions()
    this.paint()
  }
  selectText(i,seek=false) {
    this.idx=i
    this.textControls()
    if (seek && this.selected) this.seek(this.selected.start)
    this.regions()
    this.paint()
  }
  addText(duplicate=false) {
    this.player.pause()
    if (this.texts.length>=500) return this.hint('Достигнут предел надписей в одном фрагменте.',true)
    const start=this.now>=this.length-.00001 ? 0 : Math.max(0,this.now)
    const value=duplicate?{...structuredClone(this.selected),y:clamp(this.selected.y+8,5,95)}:newText(start,this.length,this.texts.length)
    this.texts.push(value)
    this.selectText(this.texts.length-1,true)
    $('textValue').focus()
    $('textValue').select()
  }
  changeTime(which,n) {
    const t=this.selected
    if (!t) return
    const value=clamp(n,0,this.length)
    if (which==='start' && value>=t.end-.009 && value<this.length-.009) {
      t.end=Math.min(this.length,value+t.end-t.start)
    }
    if (!Number.isFinite(n) || (which==='start'?t.end-value:value-t.start)<.009) {
      this.textTimes()
      return this.hint('Исчезновение должно быть позже появления. Допустимо время от 0 до '+time(this.length)+'.',true)
    }
    t[which]=value
    this.textTimes()
    this.standardHint()
    if (which==='start' && (this.now<value || this.now>=t.end)) this.seek(value)
  }
  dragText(e,i) {
    if (!this.active || e.button!==0) return
    e.preventDefault()
    this.player.pause()
    this.idx=i
    this.setTab('text')
    const node=e.currentTarget, t=this.selected, l=layoutText(t,this.dims)
    const frame=$('frame').getBoundingClientRect()
    node.setPointerCapture(e.pointerId)
    node.onpointermove=event=>{
      t.x=round(clamp(l.x+100*(event.clientX-e.clientX)/frame.width,0,100))
      t.y=round(clamp(l.y+100*(event.clientY-e.clientY)/frame.height,0,100))
      this.textPositions()
      this.paint()
    }
    node.onlostpointercapture=()=>{
      node.onpointermove=null
      const {x,y}=layoutText(t,this.dims)
      t.x=x
      t.y=y
    }
  }
  dragSubtitle(e) {
    if (!this.active || e.button!==0) return
    e.preventDefault()
    this.player.pause()
    this.setTab('cc')
    const node=e.currentTarget, y=this.cc.y, height=$('frame').getBoundingClientRect().height
    node.setPointerCapture(e.pointerId)
    node.onpointermove=event=>{
      this.cc.y=clamp(round(y+100*(event.clientY-e.clientY)/height),6,94)
      setSlider('ccY',this.cc.y)
      this.paint()
    }
    node.onlostpointercapture=()=>{node.onpointermove=null}
  }
  bind() {
    $('ccButton').onclick=()=>this.open()
    $('textButton').onclick=()=>this.open('text')
    $('ccTab').onclick=()=>this.setTab('cc')
    $('textTab').onclick=()=>{
      this.setTab('text')
      if (!this.texts.length) this.addText()
    }
    this.dialog.onpointerdown=null
    this.dialog.oncancel=e=>{e.preventDefault();if ($('inkPanel').hidden) this.finish();else this.setTab(this.tab)}
    this.dialog.onclose=()=>{if (!this.dialog.open) this.finish()}
    $('ccClose').onclick=$('ccCancel').onclick=()=>this.finish()
    $('ccSave').onclick=()=>this.finish(true)
    this.dialog.onkeydown=e=>{
      if (e.altKey || e.ctrlKey || e.metaKey || e.target.matches('input:not([type=range]), textarea, select')) return
      if (e.code==='Space' && !e.target.matches('button:focus-visible:not(#ccPlay)')) {
        e.preventDefault()
        this.player.toggle()
      } else if (['ArrowLeft','ArrowRight'].includes(e.code) && e.target.type!=='range') {
        e.preventDefault()
        const dir=e.code==='ArrowLeft'?-1:1
        if (e.shiftKey) this.seek(this.now+dir)
        else this.step(dir)
      }
    }
    $('ccSeek').oninput=e=>this.seek(+e.target.value)
    $('ccClock').onfocus=e=>{this.player.pause();e.target.select()}
    $('ccClock').onkeydown=e=>{if (e.key==='Enter') e.target.blur()}
    $('ccClock').onblur=e=>{this.seek(seconds(e.target.value));this.paint()}
    $('ccPlay').onclick=()=>this.player.toggle()
    $('ccPrev').onclick=()=>this.step(-1)
    $('ccNext').onclick=()=>this.step(1)
    $('captionStage').onclick=e=>{if (e.target===$('captionStage') || e.target===$('frame')) this.player.toggle()}
    $('ccGenerate').onclick=()=>this.generate()
    $('ccAdd').onclick=()=>this.addLine()
    $('ccEnabled').onchange=e=>{this.cc.enabled=e.target.checked;this.paint()}
    $('ccUpper').onchange=e=>{this.cc.upper=e.target.checked;this.paint()}
    $('ccColor').oninput=e=>{this.cc.color=e.target.value;this.paint()}
    $('ccBase').oninput=e=>{this.cc.baseColor=e.target.value;this.paint()}
    $('ccLanguage').onchange=e=>{this.cc.language=e.target.value}
    $('ccCount').onchange=e=>{
      this.cc.count=+e.target.value
      this.cc.lines=regroup(this.cc.lines,this.cc.count,this.app.duration)
      this.list()
    }
    $('ccImport').onclick=()=>{$('ccFile').value='';$('ccFile').click()}
    $('ccFile').onchange=e=>this.importFile(e.target.files[0])
    $('ccSrt').onclick=()=>this.download(false)
    $('ccFull').onclick=()=>this.download(true)
    $('subtitleLayer').onpointerdown=e=>this.dragSubtitle(e)
    for (const [id,prop] of [['ccSize','size'],['ccY','y']]) {
      $(id).oninput=e=>{
        this.cc[prop]=+e.target.value
        setSlider(id,this.cc[prop])
        this.paint()
      }
    }
    $('textAdd').onclick=()=>this.addText()
    $('textCopy').onclick=()=>this.addText(true)
    $('textDelete').onclick=()=>{
      this.texts.splice(this.idx,1)
      this.selectText(Math.min(this.idx,this.texts.length-1),true)
    }
    $('textSelect').onchange=e=>this.selectText(+e.target.value,true)
    $('textValue').onfocus=()=>{
      if (!this.selected) return
      this.player.pause()
      if (this.now<this.selected.start || this.now>=this.selected.end) this.seek(this.selected.start)
    }
    $('textValue').oninput=e=>{
      const t=this.selected
      t.colors=alignColors(tokensOf(t.text),tokensOf(e.target.value),t.colors)
      t.text=e.target.value
      $('textSelect').selectedOptions[0].textContent=this.label(t,this.idx)
      this.textPositions()
      this.paint()
    }
    $('textOutline').onchange=e=>{this.selected.outline=e.target.checked;this.paint()}
    $('textColor').oninput=e=>{this.selected.color=e.target.value;this.paint()}
    $('textCenter').onclick=()=>{this.selected.x=this.selected.y=50;this.textPositions();this.paint()}
    for (const [id,key] of [['textX','x'],['textY','y'],['textSize','size']]) {
      $(id).oninput=e=>{this.selected[key]=+e.target.value;this.textPositions();this.paint()}
    }
    for (const [id,key] of [['textStart','start'],['textEnd','end']]) {
      $(id).onfocus=e=>e.target.select()
      $(id).onkeydown=e=>{if (e.key==='Enter') e.target.blur()}
      $(id).onchange=e=>this.changeTime(key,seconds(e.target.value))
    }
    $('textFrom').onclick=()=>{this.player.pause();this.changeTime('start',this.now)}
    $('textUntil').onclick=()=>{this.player.pause();this.changeTime('end',this.now)}
    $('textLast').onclick=()=>this.changeTime('end',this.length)
    $('textJump').onclick=()=>this.seek(this.selected.start)
  }
}
