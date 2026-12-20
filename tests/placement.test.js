import { dimensions } from '../web/core.js'
import { boxFor,byArea,byDimension,dragCorner,place,clipLength,atPause,forExport } from '../web/placement.js'
import { lowerTime } from '../web/lower.js'

function eq(actual,expected) {
  if (JSON.stringify(actual)!==JSON.stringify(expected)) throw new Error(JSON.stringify({expected,actual}))
}

const placement = () => ({ area:.25,aspect:16/9,x:.5,y:.5,lock:true })
Deno.test('BeeCase at 25 percent and output scaling',()=>{
  const b=placement()
  eq(boxFor(b,dimensions(1080,'9:16',45)),{x:60,y:690,width:960,height:540})
  eq(boxFor(b,dimensions(720,'9:16',35)),{x:40,y:460,width:640,height:360})
  eq(boxFor(b,dimensions(540,'9:16',75)),{x:30,y:345,width:480,height:270})
  for (const w of [540,720,1080]) for (const ratio of ['9:16','4:5','1:1']) {
    const d=dimensions(w,ratio,25)
    const r=boxFor(b,d)
    eq(Math.abs(r.width*r.height/(w*d.height)-.25)<.001,true)
    eq(Math.abs(r.width/r.height-16/9)<.01,true)
    eq(boxFor(b,dimensions(w,ratio,75)),r)
  }
})
Deno.test('User-defined percentage, pixel dimensions and coordinates',()=>{
  const b=placement(),d=dimensions(1080,'9:16',45)
  byDimension(b,d,'width',720)
  eq(boxFor(b,d).height,405)
  b.lock=false
  byDimension(b,d,'height',360)
  place(b,d,12,208)
  eq(boxFor(b,d),{x:12,y:208,width:720,height:360})
  eq(b.area,.125)
  eq(byArea(b,d,.36),false)
  eq(b.area,.36)
  const r=boxFor(b,d)
  eq(Math.abs(r.width*r.height/(d.width*d.height)-.36)<.001,true)
  const narrow=placement()
  eq(byArea(narrow,d,.9),true)
  eq(boxFor(narrow,d).width,1080)
  narrow.lock=false
  byArea(narrow,d,1)
  eq(boxFor(narrow,d),{x:0,y:0,width:1080,height:1920})
  const free={...placement(),lock:false}
  byArea(free,dimensions(1080,'4:5',45),.95)
  eq(boxFor(free,d),{x:0,y:48,width:1080,height:1824})
})
Deno.test('Corner drag holds opposite corner and stays inside the canvas',()=>{
  for (const lock of [true,false]) for(const dir of ['ne','nw','se','sw']) {
    const b={...placement(),lock},d=dimensions(1080,'9:16',45)
    const r=boxFor(b,d)
    const anchor=box=>[dir.includes('w')?box.x+box.width:box.x,dir.includes('n')?box.y+box.height:box.y]
    for(const delta of [-2000,-55,0,31,4000]) {
      dragCorner(b,d,r,dir,delta,delta)
      const t=boxFor(b,d)
      eq(anchor(t),anchor(r))
      eq(t.x>=0&&t.y>=0&&t.width>=2&&t.height>=2&&t.x+t.width<=d.width&&t.y+t.height<=d.height,true)
    }
  }
})
Deno.test('The time ruler stays in source time while the exported clip includes the insertion',()=>{
  const clip={start:3,end:10,number:1,banner:{...placement(),id:'demo-banner',at:3,duration:6.5,pauseBottom:false,volume:75}}
  eq(clipLength(clip),13.5)
  eq(atPause(clip),6)
  eq(lowerTime(clip,5,false,false),2)
  eq(lowerTime(clip,6.1,false,true),9.6)
  clip.banner.pauseBottom=true
  eq(lowerTime(clip,6.1,false,true),6.1-3)
  const out=forExport(clip,dimensions(720,'9:16',50))
  eq(out.banner,{id:'demo-banner',at:3,volume:75,pauseBottom:true,box:{x:40,y:460,width:640,height:360}})
  eq(clip.banner.area,.25)
  delete clip.banner
  eq(clipLength(clip),7)
  eq(lowerTime(clip,6.1,false,true),6.1-3)
  eq(forExport(clip,null),{...clip,lower:[]})
})
