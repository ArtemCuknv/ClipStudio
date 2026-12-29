import { $,api,chooseVideo,toast,isSolo,nativeSize } from './core.js'
import { onePass } from './lower.js'
import { buildBatchClips,repeatLower } from './batch.js'

export function fileRender(state,media,items,index,mode,width,fps) {
  if (isSolo(state)) mode='empty'
  if (state.layout==='original' && width===0) {
    if (!nativeSize(media)) throw new Error('Исходное разрешение не подходит для MP4. Выберите ширину вручную.')
    width=media.width
  }
  const end=media.duration
  if (!(end>=.09)) throw new Error('Верхнее видео слишком короткое.')
  const sources=mode==='empty'?[]:mode==='rotate'?[items[index%items.length]]:items
  const lower=mode==='rotate'?repeatLower(sources[0],end):onePass(sources,0,end)
  return {
    title:media.name.replace(/\.[^.]+$/,''),width,fps,
    layout:state.layout,blurStrength:state.blurStrength,ratio:state.ratio,split:state.split,contrast:state.contrast,
    top:{...state.top,id:media.id},
    bottom:{...state.bottom,id:sources[0]?.id||null,more:sources.slice(1).map(m=>m.id)},
    clips:[{number:index+1,start:0,end,lower}]
  }
}

async function exportFiles(app,dialogs,files,form) {
  const outputs=[],errors=[]
  const total=files.length
  let stopped=false
  app.busy=true
  try {
    for (const [index,file] of files.entries()) {
      const title='Серия · '+(index+1)+' из '+total
      const controller=new AbortController()
      dialogs.begin(title,'Добавляем '+file.name)
      $('cancel').onclick=()=>controller.abort()
      try {
        const media=await api.drop(file,p=>dialogs.percent((index*100+p*.1)/total),controller.signal)
        if (!media || controller.signal.aborted) {stopped=true;break}
        $('cancel').disabled=true
        $('jobMessage').textContent='Подготовка видео…'
        const request=fileRender(app.state,media,app.queue.items,index,form.mode.value,+form.width.value,+form.fps.value)
        const job=await api.request('render',request)
        let result
        try {result=await dialogs.follow(job,{title,index,total,uploadShare:.1})}
        catch(e) {stopped=true;throw e}
        outputs.push(...result.files)
        if (result.status==='cancelled') {stopped=true;break}
        if (result.status==='error') errors.push(file.name+' — '+result.message)
      } catch(e) {
        errors.push(file.name+' — '+e.message)
        if (stopped) break
      }
    }
  } finally {app.busy=false}
  dialogs.done(stopped?'Серия остановлена':'Серия завершена',
    ['Сохранено '+outputs.length+' из '+total+'.',...errors].join('\n'),outputs)
}

async function generate(app,dialogs,form) {
  const params=Object.fromEntries(new FormData(form))
  const total=+params.count,ready=[]
  const seed=params.seed===''?Math.floor(Math.random()*1e9):+params.seed
  const direct=params.action==='export'
  delete params.action
  delete params.count
  for (const key of Object.keys(params)) if (key!=='scene') params[key]=+params[key]
  app.busy=true
  let reason=''
  try {
    for (let index=0;index<total;index++) {
      const title='Анимация · '+(index+1)+' из '+total
      dialogs.begin(title,'Подготовка сцены…')
      $('cancel').disabled=true
      const job=await api.request('generate',{...params,fps:30,seed:(seed+index)%1e9})
      const result=await dialogs.follow(job,{title,index,total})
      if (result.status!=='done') {reason=result.message;break}
      ready.push(result.result)
    }
  } catch(e) {reason=e.message}
  finally {
    dialogs.progress.close()
    dialogs.active=false
    app.busy=false
  }
  if (ready.length) {
    const list=[...app.queue.items,...ready]
    if (!await app.queue.change(list,!app.queue.items.length)) return
    if (direct && !reason) {
      const c=app.clip
      dialogs.showExport(buildBatchClips(c,ready,ready.length,c.end-c.start,app.duration))
      return
    }
  }
  if (reason) {
    dialogs.begin('Анимации','')
    dialogs.done('Создание остановлено',reason+' Добавлено в проект: '+ready.length+'.')
  } else toast('Добавлено анимаций: '+ready.length+'. Выберите «Варианты» для экспорта.')
}

export function bindSeries(app,dialogs) {
  const form=$('animationForm'),many=$('manyForm')
  let files=[]
  function scenes() {
    const scene=form.elements.scene.value
    form.elements.seconds.max=Number(form.elements.size.value)===1080?42:60
    for (const label of form.querySelectorAll('[data-scene]')) {
      label.hidden=!label.dataset.scene.split(' ').includes(scene)
      label.querySelector('input').disabled=label.hidden
    }
    $('animationHint').textContent=(scene==='rings'?'Длительность зависит от выхода шарика из колец. ':'')+
      'Каждый следующий вариант меняет цвета и движение. Готовые видео останутся в проекте.'
  }
  $('generateVideo').onclick=()=>{
    if (app.busy) return
    app.player.pause()
    const action=form.elements.action
    action.options[1].disabled=!app.clip || !app.duration
    if (action.options[1].disabled) action.value='add'
    scenes()
    $('animationDialog').showModal()
  }
  form.onchange=scenes
  form.onsubmit=e=>{
    e.preventDefault()
    $('animationDialog').close()
    generate(app,dialogs,form).catch(e=>toast(e.message,6000))
  }
  function preview() {
    const list=$('manyList'),items=app.queue.items
    list.replaceChildren()
    files.forEach((file,i)=>{
      const row=document.createElement('li')
      row.textContent=file.name+(many.mode.value==='rotate'?' → '+items[i%items.length].name:'')
      list.append(row)
    })
    $('manyHint').textContent=files.length>500?'Выберите не более 500 файлов.':
      'Файлов: '+files.length+' · Копирование на этот ПК: '+(files.reduce((n,f)=>n+f.size,0)/1048576).toFixed(1)+' МБ. Результаты попадут в exports.'
    many.querySelector('[type=submit]').disabled=!files.length || files.length>500
  }
  $('manyVideos').onclick=()=>{
    if (app.busy) return
    app.player.pause()
    files=[]
    many.width.querySelector('[value="0"]')?.remove()
    if (app.state.layout==='original') many.width.add(new Option('Как у исходника','0'),0)
    many.width.value=app.state.layout==='original' && app.state.nativeOutput!==false ? 0 : app.state.width
    many.fps.value=app.state.fps
    many.mode.closest('label').hidden=isSolo(app.state)
    many.mode.value=app.queue.items.length && !isSolo(app.state)?'rotate':'empty'
    many.mode.disabled=!app.queue.items.length
    preview()
    $('manyDialog').showModal()
  }
  $('manyPick').onclick=()=>chooseVideo(selected=>{files=selected;preview()},many,true)
  many.mode.onchange=preview
  many.onsubmit=e=>{
    e.preventDefault()
    $('manyDialog').close()
    exportFiles(app,dialogs,files,many).catch(e=>dialogs.done('Серия прервана',e.message))
  }
}
