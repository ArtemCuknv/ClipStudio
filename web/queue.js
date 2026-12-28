import { $,api,chooseVideo,clamp,time,toast,track } from './core.js'
import { icon } from './icons.js'
import { lowerIndex,lowerLength,onePass } from './lower.js'
import { bindBatchButton } from './batch.js'

// The thumbnail sampler addresses sources in one continuous index.
// Playback order comes exclusively from the clips on the timeline.
export function arrange(items) {
  let total=0
  return items.map((item,index)=>{
    const start=total
    total+=item.duration
    return {...item,index,start,end:total}
  })
}
export function locate(items,t) {
  if (!items.length) return null
  let a=0, b=items.length-1
  while (a<b) {
    const mid=(a+b)>>1
    if (t+1e-6<items[mid].end) b=mid
    else a=mid+1
  }
  const item=items[a]
  return {item,local:clamp(t-item.start,0,item.duration)}
}
export function idsOf(track) {
  return [track.id,...(track.more||[])].filter(Boolean)
}

// The preview and banner editor share the same half-open intervals.
// No piece under the cursor means no video or audio, even when a file is loaded.
export function bottomAt(items,clip,elapsed) {
  if (!clip?.lower?.length || !items.length) return null
  const length=lowerLength(clip)
  if (elapsed<-.000001 || elapsed>length+.000001) return null
  // At the out point show the last visible frame, not the next fragment.
  const t=clamp(elapsed,0,Math.max(0,length-.00001))
  const index=lowerIndex(clip.lower,t)
  if (index<0) return null
  const piece=clip.lower[index],item=items.find(m=>m.id===piece.id)
  if (!item) return null
  const following=clip.lower[index+1]
  return {item,local:piece.offset+Math.max(0,t-piece.at),piece,
    next:following && following.at<length ? items.find(m=>m.id===following.id) : null,
    nextOffset:following?.offset||0,ended:elapsed>=length}
}

export class BottomQueue {
  constructor(app) {
    this.app=app
    this.items=[]
    this.index=-1
    $('queueAdd').onclick=()=>this.pick(true)
    bindBatchButton(app)
  }
  get multi() {return this.items.length>1}
  get duration() {return this.items.at(-1)?.end||0}
  get canAppend() {return this.items.length>0}
  async restore(warnings) {
    const ids=idsOf(this.app.state.bottom)
    if (ids.length===this.items.length && this.items.every((m,i)=>m.id===ids[i])) return
    const list=[]
    for (const id of ids) {
      try {list.push(await api.request('info',{id}))}
      catch(e) {warnings.push(e.message)}
    }
    await this.install(list)
    this.prune()
  }
  prune() {
    const ids=new Set(this.items.map(m=>m.id))
    for (const clip of this.app.state.clips) {
      for (const key of ['lower','savedLower']) {
        if (Array.isArray(clip[key])) clip[key]=clip[key].filter(p=>ids.has(p.id))
      }
    }
  }
  async install(list) {
    const app=this.app,s=app.state,first=list[0]||null
    this.changing=true
    try {
      this.items=arrange(list)
      app.player.clearStandby()
      await app.attach('bottom',first)
      if (first) app.media.bottom={...first,duration:this.duration,audio:list.find(m=>m.audio)?.audio||null}
      s.bottom.id=first?.id||null
      s.bottom.more=list.slice(1).map(m=>m.id)
      this.index=-1
    } finally {this.changing=false}
  }
  async change(list,reset=false) {
    const app=this.app, prev=this.items, s=app.state
    if (app.busy || app.dialogs.active) return
    app.player.pause()
    const cursor=app.lower.cursor
    const keep=new Set(list.map(m=>m.id))
    const used=s.clips.some(c=>c.lower.some(p=>!keep.has(p.id)))
    if (used && !await app.dialogs.confirm('Убрать исходники из проекта?',
      'Связанные с ними отрезки исчезнут с нижних дорожек всех фрагментов. Файлы останутся на компьютере.','Убрать')) return
    app.checkpoint()
    app.busy=true
    try {
      await this.install(list)
      this.prune()
      if (reset) {
        s.bottom={...track(s.bottom.id,0),more:s.bottom.more}
        if (app.clip) app.clip.lower=onePass(this.items,0,lowerLength(app.clip))
      }
      app.refresh(false)
      if (app.clip && !reset) app.lower.seek(cursor)
      return true
    } catch (e) {
      await this.install(prev)
      app.refresh(false)
      toast(e.message,5500)
    } finally {app.busy=false;app.save()}
  }
  pick(append=false,at=null) {
    if (this.app.busy || this.app.dialogs.active) return
    this.app.player.pause()
    chooseVideo(files=>this.add(files,append,at),document.body,true)
  }
  async add(inputs,append=false,at=null) {
    const app=this.app
    if (!inputs.length || app.busy || app.dialogs.active) return
    app.player.pause()
    if (inputs.length===1 && !inputs[0]) return this.change([],true)
    const ready=[]
    app.busy=true
    const block=document.querySelector('[data-source="bottom"]')
    block.classList.add('file-loading')
    try {
      for (let i=0;i<inputs.length;i++) {
        const input=inputs[i]
        const media=input instanceof File ?
          await app.dialogs.drop(input,inputs.length>1?(i+1)+' из '+inputs.length:'') : input
        if (!media) return
        const prepared=await app.prepare(media)
        if (!prepared) return
        ready.push(prepared)
      }
    } catch (e) {toast(e.message,5500); return}
    finally {block.classList.remove('file-loading');app.busy=false}
    const changed=await this.change(append?[...this.items,...ready]:ready,!append)
    if (changed && app.clip && append) {
      if (at!==null) app.lower.insert(ready,at,false)
      else if (!app.clip.lower.length) app.lower.insert(ready,0,false)
      else toast('Файлы добавлены. Перетащите их на дорожку «Низ» или нажмите + у нужного файла.')
    }
  }
  render() {
    const block=document.querySelector('[data-source="bottom"]')
    block.querySelector('.file').hidden=true
    block.querySelector('.source-actions span').textContent=this.items.length?'Заменить':'Выбрать файлы'
    $('queueAdd').hidden=$('queueBox').hidden=!this.items.length
    $('queueList').replaceChildren()
    if (!$('queueBox').hidden) {
      $('queueDuration').textContent=this.app.clip?'Тяните на шкалу':''
      this.items.forEach((m,i)=>{
        const row=document.createElement('div')
        row.className='queue-row'
        row.innerHTML='<button class="queue-file"><span class="queue-number"></span><span class="queue-name"></span><small></small></button>'+
          '<button class="queue-insert" title="Вставить по курсору">'+icon('plus')+'</button>'+
          '<button class="queue-remove" title="Убрать файл из проекта">'+icon('close')+'</button>'
        const [pick,insert,remove]=row.querySelectorAll('button')
        pick.querySelector('.queue-number').textContent=i+1
        pick.querySelector('.queue-name').textContent=m.name
        pick.querySelector('small').textContent=time(m.duration,m.duration<10)
        pick.title=m.name+' · Перетащите на дорожку или нажмите для вставки по курсору'
        pick.disabled=insert.disabled=!this.app.clip
        pick.draggable=!!this.app.clip
        pick.ondragstart=e=>{
          e.dataTransfer.setData('application/x-clipstudio-lower',String(i))
          e.dataTransfer.effectAllowed='copy'
        }
        pick.onclick=insert.onclick=()=>this.app.lower.insert([m])
        insert.setAttribute('aria-label','Вставить '+m.name+' по курсору')
        remove.setAttribute('aria-label','Убрать '+m.name+' из проекта')
        remove.onclick=()=>this.change(this.items.filter((_,idx)=>idx!==i))
        $('queueList').append(row)
      })
    }
    $('queueNow').textContent='Файлы · '+this.items.length
    $('batchOpen').hidden=!this.items.length
    this.index=-1
  }
  mark(index) {
    if ($('queueBox').hidden || index===this.index || this.changing) return
    this.index=index
    const list=$('queueList'),row=list.children[index]
    list.querySelector('.current')?.classList.remove('current')
    if (!row) return
    row.classList.add('current')
    if (!list.matches(':hover')) {
      const y=row.getBoundingClientRect().top-list.getBoundingClientRect().top
      if (y<0 || y+row.offsetHeight>list.clientHeight) list.scrollTop+=y
    }
  }
}
