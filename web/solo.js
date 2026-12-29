import { $,all,isSolo,projectDimensions,toast } from './core.js'

const hints={
  original:'Пропорции исходника сохраняются. Нажмите S для разреза по курсору или ножницы для нарезки по времени.',
  single:'Выберите пропорции над видео. Перетаскивайте изображение в кадре, чтобы выбрать видимую часть.',
  blur:'Видео видно целиком. Свободное место заполняет размытая копия. Формат можно изменить над видео.'
}

// Overlays use output time. A banner adds time to the lower track only if it keeps playing.
export function cutClip(clip,at) {
  if (!Number.isFinite(at) || at-clip.start<.1-1e-6 || clip.end-at<.1-1e-6)
    throw new Error('Поставьте курсор внутри фрагмента, не ближе 0,1 с к краю.')
  const left=structuredClone(clip),right=structuredClone(clip)
  left.end=right.start=at
  const offset=at-clip.start
  const insert=clip.banner && clip.banner.at<offset ? clip.banner.duration : 0
  if (clip.banner) {
    if (clip.banner.at<offset) delete right.banner
    else {
      delete left.banner
      right.banner.at-=offset
    }
  }
  const time=offset+insert
  if (clip.texts) {
    left.texts=left.texts.filter(t=>t.start<time).map(t=>({...t,end:Math.min(t.end,time)}))
    right.texts=right.texts.filter(t=>t.end>time).map(t=>({...t,start:Math.max(t.start-time,0),end:t.end-time}))
  }
  const split=offset+(clip.banner?.pauseBottom?0:insert)
  for (const key of ['lower','savedLower']) if (Array.isArray(clip[key])) {
    left[key]=left[key].filter(p=>p.at<split).map(p=>({...p,duration:Math.min(p.duration,split-p.at)}))
    right[key]=right[key].filter(p=>p.at+p.duration>split).map(p=>{
      const skip=Math.max(0,split-p.at)
      return {...p,at:Math.max(p.at-split,0),offset:p.offset+skip,duration:p.duration-skip}
    })
  }
  return [left,right]
}

// The original two-track crop stays intact when the same video is reframed for a short.
export function changeLayout(s,mode) {
  const solo=isSolo(s)
  if (solo !== (mode!=='split')) {
    const {fit,x,y}=s.top
    const previous=s.top.otherCrop
    s.top.otherCrop={fit,x,y,ratio:s.ratio}
    Object.assign(s.top,previous ? {fit:previous.fit,x:previous.x,y:previous.y} : {fit:'cover',x:.5,y:.5})
    s.ratio=previous?.ratio || '9:16'
  }
  s.layout=mode
}

export function bindLayout(app) {
  for (const button of all('#layoutModes button')) button.onclick=()=>{
    const s=app.state,mode=button.dataset.layout
    if (app.busy || mode===(s.layout||'split')) return
    app.player.pause()
    app.checkpoint()
    changeLayout(s,mode)
    app.lower.sync()
    app.settings()
    app.player.syncBottom(true)
    app.timeline.draw()
    app.save()
  }
  $('cutHere').onclick=()=>{
    if (!app.clip || !isSolo(app.state)) return
    if (app.state.clips.length>=500) return toast('В проекте уже 500 фрагментов.')
    if (app.player.inPause) return toast('Завершите просмотр баннера перед разрезом.')
    try {
      const pair=cutClip(app.clip,app.player.pos)
      app.checkpoint()
      app.state.clips.splice(app.state.active,1,...pair)
      app.select(app.state.active+1)
    } catch(e) {toast(e.message)}
  }
  $('wholeSource').onclick=()=>{
    if (!app.clip) return
    app.checkpoint()
    app.setBounds(0,app.duration,'start')
    app.timeline.reset()
    app.save()
  }
}

export function showLayout(app) {
  const s=app.state,solo=isSolo(s),mode=solo?s.layout:'split'
  document.body.dataset.layout=mode
  document.body.classList.toggle('solo',solo)
  for (const b of all('#layoutModes button')) {
    b.disabled=false
    b.setAttribute('aria-pressed',String(b.dataset.layout===mode))
  }
  $('layoutHint').textContent=hints[mode]||''
  $('blurStrength').value=s.blurStrength??55
  $('blurValue').textContent=$('blurStrength').value+'%'
  $('cutHere').disabled=$('wholeSource').disabled=!app.duration
  $('ratioButton').disabled=mode==='original'
  $('ratioText').textContent=mode==='original'?'Исходный':s.ratio
  const dims=projectDimensions(app)
  document.querySelector('.ratio-icon').style.width=Math.min(32,Math.round(dims.width/dims.height*16))+'px'
  document.querySelector('.track-labels span').textContent=solo?'Видео':'Верх'
  for (const title of all('[data-source="top"] h3,[data-settings="top"] h3,[data-pane="top"] .empty'))
    title.lastChild.textContent=solo?'Видео':'Верхнее видео'
}
