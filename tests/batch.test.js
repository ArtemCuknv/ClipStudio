import { buildBatchClips, repeatLower } from '../web/batch.js'

function eq(actual,expected) {
  if (JSON.stringify(actual)!==JSON.stringify(expected)) throw Error(JSON.stringify({expected,actual}))
}
function throws(fn,part) {
  try {fn()} catch(e) {if (e.message.includes(part)) return; throw e}
  throw Error('Expected error containing '+part)
}

Deno.test('batch variants clone clip overlays, change duration, and fill lower track with repeats',()=>{
  const clip={start:4,end:9,lower:[{id:'old',at:0,offset:0,duration:5}],
    banner:{at:1,duration:2,pauseBottom:false,name:'spot'},texts:[{text:'hello',start:0,end:4}]}
  const items=[{id:'a',name:'A',duration:2},{id:'b',name:'B',duration:3}]
  const result=buildBatchClips(clip,items,2,4,20)
  eq(result.length,2)
  eq(result.map(c=>[c.start,c.end,c.lower]),[
    [4,8,[{id:'a',at:0,offset:0,duration:2},{id:'a',at:2,offset:0,duration:2},{id:'a',at:4,offset:0,duration:2}]],
    [4,8,[{id:'b',at:0,offset:0,duration:3},{id:'b',at:3,offset:0,duration:3}]]
  ])
  eq(result[0].banner,clip.banner)
  eq(result[0].texts,clip.texts)
  result[0].texts[0].text='changed'
  eq(clip.texts[0].text,'hello')
})

Deno.test('batch honors paused banner timing and validates count, source bounds, and piece cap',()=>{
  const clip={start:0,end:3,banner:{at:1,duration:2,pauseBottom:true},texts:[]}
  eq(buildBatchClips(clip,[{id:'a',duration:2}],1,3,5)[0].lower,
    [{id:'a',at:0,offset:0,duration:2},{id:'a',at:2,offset:0,duration:1}])
  throws(()=>buildBatchClips(clip,[{id:'a',duration:2}],2,3,5),'Количество')
  throws(()=>buildBatchClips(clip,[{id:'a',duration:2}],1,6,5),'границы')
  throws(()=>repeatLower({id:'a',duration:.01},6),'500')
})
