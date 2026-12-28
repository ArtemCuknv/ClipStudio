import { $,time } from './core.js'

const maxVariants=500
const eps=1e-6

// Reuse a source from its beginning until the lower track has no uncovered time.
export function repeatLower(source,length) {
  if (!source || !(Number.isFinite(source.duration) && source.duration>0) ||
      !(Number.isFinite(length) && length>=0)) throw new Error('Проверьте длительность исходников.')
  const count=Math.ceil(Math.max(0,length-eps)/source.duration)
  if (count>maxVariants) throw new Error('Для одного варианта получилось больше 500 отрезков нижнего видео.')
  const pieces=[]
  for (let at=0;at<length-eps;at+=source.duration) {
    pieces.push({id:source.id,at,offset:0,duration:Math.min(source.duration,length-at)})
  }
  return pieces
}

export function buildBatchClips(clip,items,count,duration,topDuration=Infinity) {
  if (!clip || !Array.isArray(items) || !items.length) throw new Error('Добавьте видео в очередь нижней дорожки.')
  if (!Number.isInteger(count) || count<1 || count>items.length || count>maxVariants)
    throw new Error('Количество вариантов должно быть от 1 до числа файлов в очереди.')
  const start=Number(clip.start)
  if (!Number.isFinite(start) || !Number.isFinite(duration) || duration<.1 || start+duration>topDuration+eps)
    throw new Error('Длительность выходит за границы верхнего видео.')
  const length=duration+(clip.banner && !clip.banner.pauseBottom ? Number(clip.banner.duration)||0 : 0)
  if (length<0 || !Number.isFinite(length)) throw new Error('Проверьте длительность баннера.')
  const chosen=items.slice(0,count)
  return chosen.map(source=>{
    const copy=structuredClone(clip)
    copy.end=start+duration
    if (copy.banner) copy.banner.at=Math.min(Math.max(0,Number(copy.banner.at)||0),duration)
    copy.lower=repeatLower(source,length)
    return copy
  })
}

export function bindBatchButton(app) {
  const list=$('batchPreview'),duration=$('batchDuration'),summary=$('batchSummary')
  const submit=$('batchForm').querySelector('[type=submit]')
  const checked=()=>app.queue.items.filter((_,i)=>list.children[i].querySelector('input').checked)
  function preview() {
    const sources=checked(),seconds=Number(duration.value)
    $('batchAll').textContent=sources.length?'Снять выбор':'Выбрать все'
    submit.disabled=true
    if (!sources.length) {
      summary.textContent='Выберите хотя бы одно нижнее видео.'
      return
    }
    try {
      if (sources.length>maxVariants) throw new Error('В одной серии может быть до 500 файлов.')
      if (!duration.validity.valid) throw new Error('Укажите длительность от 0,1 с до '+time(Number(duration.max))+'.')
      // Only the shortest source needs to be checked against the repeat limit.
      const shortest=sources.reduce((a,b)=>a.duration<b.duration?a:b)
      buildBatchClips(app.clip,[shortest],1,seconds,app.duration)
      summary.textContent='Файлов: '+sources.length+' · '+time(app.clip.start)+'–'+time(app.clip.start+seconds)
      submit.disabled=false
    } catch(e) {summary.textContent=e.message}
  }
  $('batchOpen').onclick=()=>{
    if (app.busy || !app.clip || !app.queue.items.length) return
    app.player.pause()
    duration.max=app.duration-app.clip.start
    duration.value=Math.min(app.clip.end-app.clip.start,Number(duration.max))
    list.replaceChildren()
    app.queue.items.forEach((source,i)=>{
      const row=document.createElement('li'),label=document.createElement('label')
      const box=document.createElement('input')
      box.type='checkbox'
      box.checked=i<maxVariants
      label.append(box,source.name+' · '+time(source.duration))
      row.append(label)
      list.append(row)
    })
    $('batchDialog').showModal()
    preview()
  }
  $('batchAll').onclick=()=>{
    const select=!checked().length
    list.querySelectorAll('input').forEach((box,i)=>box.checked=select && i<maxVariants)
    preview()
  }
  list.onchange=duration.oninput=preview
  $('batchForm').onsubmit=e=>{
    e.preventDefault()
    try {
      const sources=checked()
      const clips=buildBatchClips(app.clip,sources,sources.length,Number(duration.value),app.duration)
      $('batchDialog').close()
      app.dialogs.showExport(clips)
    } catch(err) {summary.textContent=err.message}
  }
}
