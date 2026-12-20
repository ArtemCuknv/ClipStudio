import { arrange, locate, idsOf, bottomAt } from '../web/queue.js'
import { lowerTime, onePass, restoreLower } from '../web/lower.js'

function eq(actual,expected) {
  if (JSON.stringify(actual)!==JSON.stringify(expected)) throw Error(JSON.stringify({expected,actual}))
}
const items=arrange([{id:'a',duration:1.2},{id:'b',duration:.9},{id:'c',duration:.8}])
Deno.test('Old multi-file playback ends after the final file, with neither wrap nor freeze',()=>{
  const clip={start:5,end:15}
  restoreLower({loop:true,offset:.5,clips:[clip]},items)
  const get=sec=>{
    const choice=bottomAt(items,clip,sec)
    return choice && [choice.item.id,Math.round(choice.local*100)/100]
  }
  eq(get(0),['a',.5])
  eq(get(.7),['b',0])
  eq(get(1.6),['c',0])
  eq(get(2.4),null)
  eq(get(5.3),null)
  eq(get(10),null)
  eq(bottomAt(items,clip,2.2).next,null)
  eq(idsOf({id:'a'}),['a'])
  eq(idsOf({id:'a',more:['b','c']}),['a','b','c'])
})
Deno.test('A moving banner advances the lower file once and can reach a gap',()=>{
  const c={start:5,end:7,banner:{at:.5,duration:1.2,pauseBottom:false},lower:onePass(items,0,3.2)}
  eq(bottomAt(items,c,lowerTime(c,6,false,true)).item.id,'c')
  eq(bottomAt(items,c,lowerTime(c,6.9,false,true)),null)
  c.banner.pauseBottom=true
  eq(bottomAt(items,c,lowerTime(c,6,false,true)).item.id,'a')
  eq(locate(items,1.2).item.id,'b')
})
