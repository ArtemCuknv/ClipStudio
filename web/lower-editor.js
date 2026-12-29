import { $,clamp,pad,round,seconds,setTime,time,toast,isSolo } from './core.js'
import { adjustLower,endOf,lowerIndex,lowerLength,lowerPosition,maxPieces,minPiece,
  onePass,placeLower,snapLower,splitLower,swapLower,visibleLower } from './lower.js'

const fileType='application/x-clipstudio-lower'
const fields={lowerAt:'at',lowerOffset:'offset',lowerDuration:'duration'}

export class LowerEditor {
  constructor(app) {
    this.app=app
    this.lane=$('lowerLane')
    this.index=-1
    this.bind()
  }
  get clip() {return this.app.clip}
  get enabled() {return !isSolo(this.app.state) && Array.isArray(this.clip?.lower)}
  get length() {return this.clip?lowerLength(this.clip):0}
  get cursor() {return clamp(this.app.player.lowerTime,0,this.length)}
  get pieces() {return this.enabled?visibleLower(this.clip):[]}
  get timeline() {return this.app.timeline}
  get ready() {return this.enabled && !this.app.busy && !this.app.dialogs.active && !this.drag}
  source(p) {return this.app.queue.items.find(m=>m.id===p.id)}
  // The upper ruler always stays in source time. A moving banner background
  // has its own longer clock, scaled to the same selection and marked in gold.
  get scale() {return (this.clip.end-this.clip.start)/this.length}
  x(t) {return this.timeline.position(this.clip.start+t*this.scale)}
  timeAt(clientX) {
    const ruler=this.timeline
    return clamp((ruler.start+ruler.at(clientX)*ruler.span-this.clip.start)/this.scale,0,this.length)
  }
  seek(t) {
    const player=this.app.player, target=lowerPosition(this.clip,t)
    if (target.insert!==undefined) {
      if (!player.inPause) player.previewInsert()
      player.pause()
      player.scrubInsert(target.insert)
    } else player.seek(target.pos,target.passed)
    if (!this.drag) this.timeline.ensure(this.clip.start+this.cursor*this.scale)
  }
  sync() {
    this.index=this.pieces.length?0:-1
    $('lowerHint').hidden=$('lowerTools').hidden=this.lane.hidden=!this.enabled
    $('lowerArrange').disabled=!this.app.queue.items.length
    this.app.queue.render()
    this.draw()
  }
  draw() {
    const b=this.clip?.banner
    const separate=this.enabled && !!b && !b.pauseBottom
    this.timeline.lanes.classList.toggle('separate-clock',separate)
    if (!this.enabled) return
    const pieces=this.pieces,blocks=$('lowerBlocks'),w=this.timeline.width
    if (this.index>=pieces.length) this.index=pieces.length-1
    while (blocks.childElementCount>pieces.length) blocks.lastChild.remove()
    const rect=(node,start,end)=>{
      const left=clamp(start,0,w),right=clamp(end,0,w)
      node.hidden=right<=left
      node.style.left=left+'px'
      node.style.width=Math.max(1,right-left)+'px'
    }
    const empty=$('lowerEmpty')
    if (pieces.length) empty.hidden=true
    else {
      rect(empty,this.x(0),this.x(this.length))
      if (parseFloat(empty.style.width)<165) empty.hidden=true
    }
    pieces.forEach((p,i)=>{
      let node=blocks.children[i]
      if (!node) {
        node=document.createElement('div')
        node.className='lower-piece'
        node.dataset.index=i
        node.setAttribute('role','button')
        node.tabIndex=0
        node.innerHTML='<span></span><i class="lower-grip left" data-edge="left"></i><i class="lower-grip right" data-edge="duration"></i>'
        node.onkeydown=e=>{
          if (e.key==='Enter'||e.code==='Space') {
            e.preventDefault()
            e.stopPropagation()
            this.select(i,this.pieces[i].at)
          }
        }
        blocks.append(node)
      }
      const left=this.x(p.at),right=this.x(endOf(p))
      rect(node,left,right)
      node.classList.toggle('chosen',i===this.index)
      node.classList.toggle('cut-left',left<-.1)
      node.classList.toggle('cut-right',right>w+.1)
      node.setAttribute('aria-pressed',String(i===this.index))
      const name=this.source(p)?.name||'Видео'
      node.querySelector('span').textContent=name+'  ·  '+time(p.duration,round(p.duration)%1!==0)
      node.title=name+' · '+time(p.at)+' — '+time(endOf(p))+' · В файле с '+time(p.offset)
      node.setAttribute('aria-label',node.title)
    })
    if (separate) rect($('lowerBanner'),this.x(b.at),this.x(b.at+b.duration))
    else $('lowerBanner').hidden=true
    this.updateFields(pieces)
    this.updateCursor()
  }
  updateFields(pieces=this.pieces) {
    const p=pieces[this.index]
    const name=p?this.source(p)?.name:null
    $('lowerName').textContent=name || (pieces.length?'Выберите отрезок':'Вставьте ролик')
    $('lowerName').title='Фрагмент '+pad(this.app.state.active+1)+(name?' · '+name:'')
    for (const [id,key] of Object.entries(fields)) {
      const el=$(id)
      el.disabled=!p
      if (p) setTime(el,p[key])
      else el.value=''
    }
    $('lowerDelete').disabled=!p
    $('lowerLeft').disabled=!p || !this.index
    $('lowerRight').disabled=!p || this.index===pieces.length-1
    $('lowerCopy').disabled=!p || endOf(p)>this.length-minPiece
    $('lowerClear').disabled=!this.clip.lower.length
  }
  updateCursor() {
    if (!this.enabled) return
    const t=this.cursor, p=this.clip.lower[lowerIndex(this.clip.lower,t)]
    const line=$('lowerCursor'), x=this.x(t)
    line.hidden=!this.timeline.lanes.classList.contains('separate-clock') || x<0 || x>this.timeline.width
    if (!line.hidden) line.style.left=x+'px'
    $('lowerTime').textContent=time(t)+' / '+time(this.length)
    $('lowerSplit').disabled=!p || t-p.at<minPiece || Math.min(endOf(p),this.length)-t<minPiece
  }
  select(index,t) {
    this.index=index
    this.seek(t)
    this.draw()
  }
  apply(pieces,index,t,checkpoint=true) {
    if (pieces.length>maxPieces) return toast('До 500 отрезков на нижней дорожке одного фрагмента.')
    if (checkpoint) this.app.checkpoint()
    this.clip.lower=pieces
    $('clipList').querySelector('.selected')?.classList.toggle('has-lower',!!pieces.length)
    this.select(index,t)
    this.timeline.drawStrips()
    this.app.save()
  }
  insert(sources,at=this.cursor,checkpoint=true) {
    if (!this.ready || !sources.length) return
    if (at>this.length-minPiece) return toast('Переместите курсор раньше конца фрагмента.')
    let pieces=this.clip.lower,t=at,first,count=0
    for (const source of sources) {
      const duration=Math.min(source.duration,this.length-t)
      if (duration<minPiece) break
      const p={id:source.id,offset:0,at:t,duration}
      pieces=placeLower(pieces,p)
      if (!first) first=p
      t+=duration
      count++
    }
    if (!first) return
    this.apply(pieces,pieces.indexOf(first),at,checkpoint)
    if (count<sources.length) toast('Часть роликов не поместилась. Они доступны в списке слева.')
  }
  edit(id,key) {
    const p=this.pieces[this.index],el=$(id)
    if (!this.ready || !p) return
    const value=seconds(el.value)
    setTime(el,p[key])
    if (!Number.isFinite(value)) return toast('Укажите секунды или время в формате 01:23.45.')
    if (value===round(p[key])) return
    const part=adjustLower(p,key,value,this.source(p).duration,this.length)
    const next=placeLower(this.clip.lower,part,this.index)
    this.apply(next,next.indexOf(part),part.at)
    if (round(part[key])!==value) toast('Время ограничено длиной файла или фрагмента.')
  }
  split() {
    if (!this.ready) return
    const pieces=this.clip.lower,t=this.cursor,i=lowerIndex(pieces,t)
    const next=this.length-t>=minPiece && splitLower(pieces,i,t)
    if (!next) return toast('Установите курсор внутри нижнего ролика, подальше от краёв.')
    this.apply(next,i+1,t)
  }
  duplicate() {
    if (!this.ready) return
    const p=this.pieces[this.index]
    if (!p) return
    if (endOf(p)>this.length-minPiece) return toast('В конце фрагмента нет места для копии.')
    const copy={...p,at:endOf(p),duration:Math.min(p.duration,this.length-endOf(p))}
    const next=placeLower(this.clip.lower,copy)
    this.apply(next,next.indexOf(copy),copy.at)
  }
  swap(step) {
    if (!this.ready || this.index<0) return
    const visible=this.pieces,next=swapLower(visible,this.index,step)
    if (!next) return
    const index=this.index+step
    this.apply(next.concat(this.clip.lower.slice(visible.length)),index,next[index].at)
  }
  remove() {
    if (!this.ready || this.index<0) return
    const next=this.clip.lower.slice()
    const [removed]=next.splice(this.index,1)
    this.apply(next,-1,removed.at)
  }
  begin(e) {
    if (!this.ready || e.button!==0 || !e.isPrimary) return
    const node=e.target.closest('.lower-piece')
    const time=this.timeAt(e.clientX)
    if (!node && (e.clientX<this.lane.getBoundingClientRect().left+this.x(0) ||
        e.clientX>this.lane.getBoundingClientRect().left+this.x(this.length))) return
    e.stopPropagation()
    e.preventDefault()
    this.lane.focus({preventScroll:true})
    const index=node?+node.dataset.index:-1
    this.app.player.pause()
    const original=this.clip.lower, pieces=this.pieces, part=pieces[index]
    const kind=e.target.dataset.edge||'at'
    this.drag={original,pieces,index,part,kind,x:e.clientX,cursor:this.cursor,
      secondsPerPixel:this.timeline.span/this.timeline.width/this.scale}
    this.lane.setPointerCapture(e.pointerId)
    this.select(index,time)
  }
  move(e) {
    const d=this.drag
    if (!d) return
    if (!d.part) {this.seek(this.timeAt(e.clientX));return}
    const dx=e.clientX-d.x
    if (!d.changed) {
      if (Math.abs(dx)<3) return
      this.app.checkpoint()
      d.changed=true
      this.lane.classList.add(d.kind==='at'?'moving':'trimming')
    }
    const initial=d.kind==='duration'?d.part.duration:d.part.at
    let value=round(initial+dx*d.secondsPerPixel)
    if (!e.altKey) value=snapLower(d.pieces,d.index,d.kind,value,this.length,d.cursor,6*d.secondsPerPixel)
    const part=adjustLower(d.part,d.kind,value,this.source(d.part).duration,this.length)
    const next=placeLower(d.original,part,d.index)
    if (next.length>maxPieces) {d.overflow=true;return}
    d.overflow=false
    this.clip.lower=next
    const preview=d.kind==='duration'?endOf(part)-Math.min(1/this.app.state.fps,part.duration/2):part.at
    this.select(next.indexOf(part),preview)
    this.timeline.drawStrips()
  }
  finish(cancel=false) {
    const d=this.drag
    if (!d) return
    this.drag=null
    this.lane.classList.remove('moving','trimming')
    if (cancel || d.overflow) {
      this.clip.lower=d.original
      this.select(d.index,d.cursor)
      if (d.overflow) toast('Слишком много отрезков на дорожке.')
    }
    this.timeline.drawStrips()
    this.app.save()
  }
  bind() {
    $('lowerInsert').onclick=e=>{
      if (!this.ready) return
      this.app.player.pause()
      const at=this.cursor,queue=this.app.queue
      const options=queue.items.map(m=>[m.name+' · '+time(m.duration,round(m.duration)%1!==0),'video',()=>this.insert([m],at)])
      options.push(['Выбрать файлы…','folder',()=>queue.pick(true,at)])
      this.app.dialogs.menu(e.currentTarget,options)
    }
    $('lowerClear').onclick=()=>{if (this.ready) this.apply([],-1,0)}
    $('lowerArrange').onclick=()=>{
      if (this.ready) this.apply(onePass(this.app.queue.items,0,this.length),0,0)
    }
    $('lowerSplit').onclick=()=>this.split()
    $('lowerLeft').onclick=()=>this.swap(-1)
    $('lowerRight').onclick=()=>this.swap(1)
    $('lowerCopy').onclick=()=>this.duplicate()
    $('lowerDelete').onclick=()=>this.remove()
    for (const [id,key] of Object.entries(fields)) {
      const el=$(id)
      el.onfocus=()=>{this.app.player.pause();el.select()}
      el.onblur=()=>this.edit(id,key)
      el.onkeydown=e=>{
        if (e.key==='Escape') el.value=time(this.pieces[this.index]?.[key])
        if (e.key==='Escape'||e.key==='Enter') el.blur()
      }
    }
    const lane=this.lane
    lane.onpointerdown=e=>this.begin(e)
    lane.onpointermove=e=>this.move(e)
    lane.onpointercancel=()=>this.finish(true)
    lane.onlostpointercapture=()=>this.finish()
    const clear=()=>{lane.classList.remove('drop-active');$('lowerDrop').hidden=true}
    lane.ondragover=e=>{
      if (!this.ready || ![fileType,'Files'].some(t=>e.dataTransfer.types.includes(t))) return
      e.preventDefault()
      e.stopPropagation()
      e.dataTransfer.dropEffect='copy'
      lane.classList.add('drop-active')
      $('lowerDrop').hidden=false
      $('lowerDrop').style.left=this.x(this.timeAt(e.clientX))+'px'
    }
    lane.ondragleave=e=>{if (!lane.contains(e.relatedTarget)) clear()}
    lane.ondrop=e=>{
      clear()
      if (!this.ready || !e.dataTransfer.types.includes(fileType)) return
      e.stopPropagation()
      e.preventDefault()
      const source=this.app.queue.items[+e.dataTransfer.getData(fileType)]
      if (source) this.insert([source],round(this.timeAt(e.clientX)))
    }
    document.addEventListener('dragend',clear)
  }
}
