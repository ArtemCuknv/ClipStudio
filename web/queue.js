import { $,api,chooseVideo,clamp,time,toast,track } from './core.js'
import { icon } from './icons.js'

// Each item owns a half-open interval of the lower track. Keep the primary
// file in track.id to support existing single-video projects.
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

export class BottomQueue {
  constructor(app) {
    this.app=app
    this.items=[]
    this.index=-1
    $('queueAdd').onclick=()=>this.pick(true)
  }
  get multi() {return this.items.length>1}
  get duration() {return this.items.at(-1)?.end||0}
  get canAppend() {return this.multi || this.items.length===1 && !this.items[0].demo}
  async restore(warnings) {
    const ids=idsOf(this.app.state.bottom)
    if (ids.length===this.items.length && this.items.every((m,i)=>m.id===ids[i])) return
    const list=[]
    for (const id of ids) {
      try {list.push(await api.request('info',{id}))}
      catch(e) {warnings.push(e.message)}
    }
    await this.install(list)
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
      if (!(s.offset>=0 && s.offset<this.duration)) s.offset=0
      this.index=-1
    } finally {this.changing=false}
  }
  async change(list,reset=false) {
    const app=this.app, prev=this.items, s=app.state
    if (app.busy || app.dialogs.active) return
    app.player.pause()
    app.checkpoint()
    app.busy=true
    try {
      await this.install(list)
      if (reset) {
        s.bottom={...track(s.bottom.id,0),more:s.bottom.more}
        s.offset=0
      }
      app.refresh(false)
    } catch (e) {
      await this.install(prev)
      app.refresh(false)
      toast(e.message,5500)
    } finally {app.busy=false;app.save()}
  }
  pick(append=false) {
    if (this.app.busy || this.app.dialogs.active) return
    this.app.player.pause()
    chooseVideo(files=>this.add(files,append),document.body,true)
  }
  async add(inputs,append=false) {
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
    await this.change(append?[...this.items,...ready]:ready,!append)
  }
  reorder(index,step) {
    const list=this.items.slice(), to=index+step
    if (to<0 || to>=list.length) return
    const [item]=list.splice(index,1)
    list.splice(to,0,item)
    return this.change(list)
  }
  beginAt(item) {
    const app=this.app
    if (!app.clip||app.busy) return
    app.checkpoint()
    app.state.offset=item.start
    app.settings()
    app.player.seek(app.clip.start)
    app.timeline.drawStrips()
    app.save()
  }
  render() {
    const block=document.querySelector('[data-source="bottom"]')
    block.querySelector('.file').hidden=this.items.length!==1
    block.querySelector('.source-actions span').textContent=this.items.length?'Заменить':'Выбрать файлы'
    $('queueAdd').hidden=!this.items.length
    $('queueBox').hidden=!this.multi
    $('loopLabel').textContent=this.multi?'Зациклить очередь':'Зациклить'
    $('queueList').replaceChildren()
    if (!this.multi) return
    $('queueDuration').textContent='Всего '+time(this.duration,this.duration<60)
    this.items.forEach((m,i)=>{
      const row=document.createElement('div')
      row.className='queue-row'
      row.innerHTML='<button class="queue-file"><span class="queue-number"></span><span class="queue-name"></span><small></small></button>'+
        '<button class="queue-up" title="Переместить выше" aria-label="Переместить выше">'+icon('up')+'</button>'+
        '<button class="queue-down" title="Переместить ниже" aria-label="Переместить ниже">'+icon('down')+'</button>'+
        '<button class="queue-remove" title="Убрать из очереди" aria-label="Убрать из очереди">'+icon('close')+'</button>'
      const [pick,up,down,remove]=row.querySelectorAll('button')
      pick.title=m.name+' · Начать очередь с '+time(m.start)
      pick.querySelector('.queue-number').textContent=i+1
      pick.querySelector('.queue-name').textContent=m.name
      pick.querySelector('small').textContent=time(m.duration,m.duration<10)
      pick.onclick=()=>this.beginAt(m)
      up.disabled=i===0
      down.disabled=i===this.items.length-1
      up.onclick=()=>this.reorder(i,-1)
      down.onclick=()=>this.reorder(i,1)
      remove.onclick=()=>this.change(this.items.filter((_,idx)=>idx!==i))
      $('queueList').append(row)
    })
    this.index=-1
    this.mark(0)
  }
  mark(index) {
    if (!this.multi || index===this.index || this.changing) return
    this.index=index
    $('queueNow').textContent='Видео '+(index+1)+' из '+this.items.length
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
