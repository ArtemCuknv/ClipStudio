import { fileRender } from '../web/series.js'
import { defaults } from '../web/core.js'

function check(test) { if (!test) throw new Error('Unexpected render plan') }
const files=[{id:'a',duration:2},{id:'b',duration:1}]
const top={id:'top',duration:2.5,name:'тест.1.mp4'}

Deno.test('File series rotates lower sources and trims repeats to the full input',()=>{
  const state={...defaults(),captions:{words:['old']}}
  const before=JSON.stringify(state)
  const job=fileRender(state,top,files,3,'rotate',540,60)
  check(job.title==='тест.1' && job.top.id==='top' && job.bottom.id==='b')
  check(job.width===540 && job.fps===60 && job.clips[0].number===4)
  check(job.clips[0].lower.map(p=>p.duration).join(',')==='1,1,0.5')
  check(job.clips[0].end===2.5 && !job.captions && JSON.stringify(state)===before)
})
Deno.test('File series supports one pass and an empty bottom without a demo fallback',()=>{
  const job=fileRender(defaults(),top,files,0,'sequence',720,30)
  check(job.bottom.more.join(',')==='b')
  check(job.clips[0].lower.map(p=>p.duration).join(',')==='2,0.5')
  for (const items of [[],files]) {
    const empty=fileRender(defaults(),top,items,0,'empty',720,30)
    check(!empty.bottom.id && !empty.bottom.more.length && !empty.clips[0].lower.length)
  }
})
Deno.test('Unusable series inputs fail before render submission',()=>{
  for (const duration of [0,.01,NaN]) {
    let rejected=false
    try { fileRender(defaults(),{...top,duration},files,0,'rotate',720,30) }
    catch {rejected=true}
    check(rejected)
  }
})
