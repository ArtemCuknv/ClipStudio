import { defaults, projectDimensions, isSolo } from '../web/core.js'
import { cutClip,changeLayout } from '../web/solo.js'
import { fileRender } from '../web/series.js'
function eq(a,b) {
  if (JSON.stringify(a)!==JSON.stringify(b)) throw new Error(JSON.stringify({actual:a,expected:b}))
}
const source={width:1280,height:720,duration:5,id:'top',name:'test.mp4'}

Deno.test('Switching layouts restores separate framing and the native batch width',()=>{
  const s=defaults()
  s.top.x=.25
  s.top.fit='contain'
  s.ratio='1:1'
  changeLayout(s,'single')
  eq([s.top.x,s.top.fit,s.ratio],[.5,'cover','9:16'])
  s.ratio='16:9'
  s.top.x=.8
  changeLayout(s,'blur')
  changeLayout(s,'split')
  eq([s.top.x,s.top.fit,s.ratio],[.25,'contain','1:1'])
  changeLayout(s,'original')
  eq([s.top.x,s.ratio],[.8,'16:9'])
  eq(fileRender(s,source,[],0,'empty',0,30).width,1280)
})

Deno.test('Solo format dimensions remain even and old projects stay split',()=>{
  const state=defaults(),app={state,media:{top:source}}
  eq(isSolo(state),false)
  eq(projectDimensions(app,540),{width:540,height:960,boundary:432})
  for (const layout of ['single','blur','original']) {
    state.layout=layout
    eq(isSolo(state),true)
    const h=layout==='original'?304:960
    eq(projectDimensions(app,540),{width:540,height:h,boundary:h})
  }
  eq(projectDimensions(app,1080).height,608)
  app.media.top={width:720,height:1280}
  eq(projectDimensions(app,1080).height,1920)
  state.layout='single'
  state.ratio='16:9'
  eq(projectDimensions(app,540).height,304)
})

Deno.test('Solo cuts keep overlapping titles, split lower offsets and never duplicate banners',()=>{
  for (const pauseBottom of [true,false]) {
    const clip={start:5,end:15,banner:{at:1,duration:2,pauseBottom},
      lower:[{id:'m',at:1,offset:4,duration:9}],texts:[{start:1,end:3},{start:4,end:9}]}
    const original=structuredClone(clip)
    const [a,b]=cutClip(clip,9)
    eq([a.start,a.end,b.start,b.end],[5,9,9,15])
    eq(a.banner,clip.banner)
    eq(b.banner,undefined)
    eq(a.texts,[{start:1,end:3},{start:4,end:6}])
    eq(b.texts,[{start:0,end:3}])
    eq(a.lower[0].duration,pauseBottom?3:5)
    eq(b.lower[0],{id:'m',at:0,offset:pauseBottom?7:9,duration:pauseBottom?6:4})
    eq(clip,original)
    const parts=cutClip(clip,6)
    eq(parts[0].banner,undefined)
    eq(parts[1].banner.at,0)
  }
})
Deno.test('Cut rejects cursor outside the selected interval or too close to either edge',()=>{
  for (const t of [NaN,0,1.05,2.95,4]) {
    let rejected=false
    try { cutClip({start:1,end:3},t) } catch { rejected=true }
    eq(rejected,true)
  }
})
Deno.test('Series ignores hidden lower tracks for every solo layout',()=>{
  for (const layout of ['original','blur','single']) {
    const job=fileRender({...defaults(),layout},source,[],0,'rotate',720,30)
    eq(job.layout,layout)
    eq(job.bottom.id,null)
    eq(job.clips[0].lower,[])
  }
})
