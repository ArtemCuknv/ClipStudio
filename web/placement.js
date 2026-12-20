import { clamp } from './core.js'

// Area is a fraction of the output, not of either video pane. The anchor
// describes the fraction of the remaining space to the left and above.
// Thus a change in resolution preserves both area and edge alignment.
export function boxFor(b,d) {
  // With the lock open, keep the chosen area when switching to a
  // narrower or shorter canvas, even when the old shape would not fit.
  const ratio=d.width/d.height
  const aspect=b.lock?b.aspect:clamp(b.aspect,b.area*ratio,ratio/b.area)
  const scale = Math.sqrt(Math.max(0,b.area)*d.width*d.height/aspect)
  const h = Math.min(d.height, d.width/aspect, scale)
  const width = clamp(Math.round(h*aspect),2,d.width)
  const height = clamp(Math.round(h),2,d.height)
  return {
    x:Math.round(clamp(b.x,0,1)*(d.width-width)),
    y:Math.round(clamp(b.y,0,1)*(d.height-height)),
    width, height
  }
}

export function applyBox(b,d,node) {
  const box = boxFor(b,d)
  const pct = (n,k)=>100*n/k+'%'
  Object.assign(node.style,{
    width:pct(box.width,d.width),height:pct(box.height,d.height),
    left:pct(box.x,d.width),top:pct(box.y,d.height)
  })
  return box
}

export function place(b,d,x,y,box=boxFor(b,d)) {
  if (d.width>box.width) b.x=clamp(x/(d.width-box.width),0,1)
  if (d.height>box.height) b.y=clamp(y/(d.height-box.height),0,1)
}

export function resize(b,d,w,h) {
  w=clamp(w,2,d.width)
  h=clamp(h,2,d.height)
  b.area=w*h/(d.width*d.height)
  if (!b.lock) b.aspect=w/h
}

export function byArea(b,d,value) {
  const area=clamp(value,.00001,1)
  const ratio=d.width/d.height
  const maxArea=Math.min(b.aspect/ratio,ratio/b.aspect)
  if (!b.lock && area>maxArea) {
    b.aspect=b.aspect>ratio ? ratio/area : ratio*area
  }
  b.area=b.lock ? Math.min(area,maxArea) : area
  return b.lock && area>maxArea+.000001
}

export function byDimension(b,d,key,n) {
  const box=boxFor(b,d)
  if (!b.lock) {
    resize(b,d,key==='width'?n:box.width,key==='height'?n:box.height)
    return
  }
  const h=clamp(key==='width'?n/b.aspect:n,Math.max(2,2/b.aspect),Math.min(d.height,d.width/b.aspect))
  resize(b,d,h*b.aspect,h)
}

export function dragCorner(b,d,initial,which,dx,dy) {
  const left=which.includes('w'),top=which.includes('n')
  const x=left?initial.x+initial.width:initial.x
  const y=top?initial.y+initial.height:initial.y
  const maxW=left?x:d.width-x,maxH=top?y:d.height-y
  let w=initial.width+(left?-dx:dx),h=initial.height+(top?-dy:dy)
  if (b.lock) {
    // Orthogonal projection of the cursor onto the aspect-ratio diagonal.
    h=clamp((b.aspect*w+h)/(b.aspect*b.aspect+1),
      Math.max(2,2/b.aspect),Math.min(maxH,maxW/b.aspect))
    w=h*b.aspect
  } else {
    w=clamp(Math.round(w),2,maxW)
    h=clamp(Math.round(h),2,maxH)
  }
  resize(b,d,w,h)
  const newBox=boxFor(b,d)
  place(b,d,left?x-newBox.width:x,top?y-newBox.height:y,newBox)
}

export function atPause(clip) {
  return clip.start + clamp(clip.banner.at,0,clip.end-clip.start)
}

export function clipLength(clip) {
  return clip.end-clip.start+(clip.banner?.duration||0)
}

export function bottomClock(clip,t) {
  const b=clip.banner
  return b && !b.pauseBottom && t>atPause(clip) ? t+b.duration : t
}

export function forExport(clip,dims) {
  if (!clip.banner) return clip
  const {id,at,volume,pauseBottom}=clip.banner
  return {...clip,banner:{id,at,volume,pauseBottom,box:boxFor(clip.banner,dims)}}
}
