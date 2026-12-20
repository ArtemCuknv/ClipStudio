import {clamp} from './core.js'

// All positions here are relative to the beginning of the lower track of
// one fragment. Only a banner that keeps the lower video running adds time.
export const lowerLength = clip => clip.end-clip.start+
  (clip.banner && !clip.banner.pauseBottom ? clip.banner.duration||0 : 0)
export const endOf = piece => piece.at+piece.duration
export const minPiece = .04
export const maxPieces = 500
const eps = .000001

export function lowerTime(clip,pos,inPause,passed,insertTime=0) {
  const b=clip.banner
  const extra=!b||b.pauseBottom ? 0 : inPause ? insertTime : passed ? b.duration : 0
  return pos-clip.start+extra
}

export function lowerPosition(clip,time) {
  const t=clamp(time,0,lowerLength(clip)), b=clip.banner
  if (b && !b.pauseBottom && t>=b.at) {
    if (t<b.at+b.duration) return {pos:clip.start+b.at,insert:t-b.at}
    return {pos:clip.start+t-b.duration,passed:true}
  }
  return {pos:clip.start+t}
}

// Place each source at most once. Never extend the final frame into a gap.
export function onePass(items,offset,length) {
  const result=[]
  let at=0
  for (const source of items) {
    if (at>=length-eps || result.length===maxPieces) break
    if (offset>=source.duration-eps) {
      offset=Math.max(0,offset-source.duration)
      continue
    }
    const duration=Math.min(source.duration-offset,length-at)
    result.push({id:source.id,at,offset,duration})
    at+=duration
    offset=0
  }
  return result
}

// Old projects stored a looping source list, sometimes with a saved manual
// edit. Recover that edit (including an intentional empty track) first.
// Consume the old list just once across the remaining exported fragments.
export function restoreLower(state,items) {
  let offset=Number.isFinite(state.offset)?Math.max(0,state.offset):0
  // Old projects saved false even when the switch was never touched.
  // Migrate once so a later choice to keep playing survives reload and undo.
  const legacy=(state.version??1)<2
  for (const clip of state.clips) {
    if (clip.banner && (legacy || clip.banner.pauseBottom==null)) clip.banner.pauseBottom=true
    if (!Array.isArray(clip.lower)) {
      if (Array.isArray(clip.savedLower)) clip.lower=clip.savedLower
      else {
        const length=lowerLength(clip)
        clip.lower=onePass(items,offset,length)
        offset+=length
      }
    }
    delete clip.savedLower
  }
  if (legacy) state.version=2
  delete state.loop
  delete state.offset
}

// Re-cutting the main source must not restart the lower file at each cut.
// Project the existing edits onto source time, omitting removed banner time.
export function recutLower(previous,clips) {
  for (const clip of previous) {
    const b=clip.banner, length=clip.end-clip.start
    const ranges=b && !b.pauseBottom ? [[0,b.at,0],[b.at,length,b.duration]] : [[0,length,0]]
    for (const to of clips) {
      if (to.start>=clip.end || to.end<=clip.start) continue
      for (const [from,end,extra] of ranges) {
        const left=Math.max(from,to.start-clip.start)+extra
        const right=Math.min(end,to.end-clip.start)+extra
        if (right<=left) continue
        for (const p of clip.lower) {
          if (p.at>=right) break
          const begin=Math.max(left,p.at), duration=Math.min(right,endOf(p))-begin
          if (duration<=eps) continue
          const part={id:p.id,at:Math.max(0,begin-extra+clip.start-to.start),offset:p.offset+(begin-p.at),duration}
          if (!to.lower.length || endOf(to.lower.at(-1))<=part.at+eps) to.lower.push(part)
          else to.lower=placeLower(to.lower,part)
          if (to.lower.length>maxPieces) return false
        }
      }
    }
  }
  return true
}

// Moving a fragment boundary temporarily hides out-of-range material.
// Retain the original edit in the project so extending the fragment restores it.
export function visibleLower(clip) {
  const length=lowerLength(clip)
  return (clip.lower||[]).filter(p=>p.at<length-eps).map(p=>endOf(p)>length ?
    {...p,duration:length-p.at} : p)
}

// Half-open intervals: a cut belongs to the piece on the right. Silence and a
// black pane are intentional wherever no piece covers the requested time.
export function lowerIndex(pieces,t) {
  let lo=0, hi=pieces.length
  while (lo<hi) {
    const mid=(lo+hi)>>1
    if (endOf(pieces[mid])<=t+eps) lo=mid+1
    else hi=mid
  }
  return lo<pieces.length && pieces[lo].at<=t+eps ? lo : -1
}

// Overwrite only the covered interval. The surviving tail keeps playing
// from its original source time, even when the new clip splits it in two.
export function placeLower(pieces,part,replace=-1) {
  const next=[], end=endOf(part)
  pieces.forEach((p,index)=>{
    if (index===replace) return
    if (endOf(p)<=part.at+eps || p.at>=end-eps) { next.push(p);return }
    if (part.at>p.at+eps) next.push({...p,duration:part.at-p.at})
    if (endOf(p)>end+eps) next.push({...p,at:end,offset:p.offset+(end-p.at),duration:endOf(p)-end})
  })
  next.push(part)
  return next.sort((a,b)=>a.at-b.at)
}

export function splitLower(pieces,index,t) {
  const piece=pieces[index]
  if (!piece || t-piece.at<minPiece-eps || endOf(piece)-t<minPiece-eps) return null
  const next=pieces.slice()
  next.splice(index,1,{...piece,duration:t-piece.at},
    {...piece,at:t,duration:endOf(piece)-t,offset:piece.offset+(t-piece.at)})
  return next
}

// Swap two neighbours as a unit, preserving both trims and the gap between them.
export function swapLower(pieces,index,step) {
  const i=Math.min(index,index+step),a=pieces[i],b=pieces[i+1]
  if (!a || !b || Math.abs(step)!==1) return null
  const next=pieces.slice()
  next.splice(i,2,{...b,at:a.at},{...a,at:endOf(b)-a.duration})
  return next
}

export function adjustLower(p,kind,value,sourceLength,length) {
  const min=Math.min(minPiece,p.duration)
  if (kind==='at') {
    const at=clamp(value,0,length-min)
    return {...p,at,duration:Math.min(p.duration,length-at)}
  }
  if (kind==='left') {
    const at=clamp(value,Math.max(0,p.at-p.offset),endOf(p)-min)
    return {...p,at,offset:Math.max(0,p.offset+(at-p.at)),duration:endOf(p)-at}
  }
  if (kind==='offset') {
    const offset=clamp(value,0,sourceLength-min)
    return {...p,offset,duration:Math.min(p.duration,sourceLength-offset)}
  }
  return {...p,duration:clamp(value,min,Math.min(length-p.at,sourceLength-p.offset))}
}

export function snapLower(pieces,index,kind,value,length,cursor,tolerance) {
  const piece=pieces[index], points=[0,length,cursor]
  pieces.forEach((p,i)=>{ if (i!==index) points.push(p.at,endOf(p)) })
  const edges=kind==='at'?[0,piece.duration]:kind==='duration'?[piece.at]:[0]
  let best=value,distance=tolerance
  for (const point of points) for (const edge of edges) {
    const delta=Math.abs(point-(value+edge))
    if (delta<distance) { best=point-edge;distance=delta }
  }
  return best
}
