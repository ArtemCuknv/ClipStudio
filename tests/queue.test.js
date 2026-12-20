import { arrange, locate, idsOf } from '../web/queue.js'
import { sourceTime } from '../web/core.js'
import { bottomClock } from '../web/placement.js'

function eq(actual,expected) {
  if (JSON.stringify(actual)!==JSON.stringify(expected)) throw Error(JSON.stringify({expected,actual}))
}
const items=arrange([{id:'a',duration:1.2},{id:'b',duration:.9},{id:'c',duration:.8}])
Deno.test('Lower queue starts at any offset and loops the entire sequence',()=>{
  const length=items.at(-1).end
  const get=(sec,loop=true)=>{
    const choice=locate(items,sourceTime(sec+5,5,.5,length,loop))
    return [choice.item.id,Math.round(choice.local*100)/100]
  }
  eq(get(0),['a',.5])
  eq(get(.7),['b',0])
  eq(get(1.6),['c',0])
  eq(get(2.4),['a',0])
  eq(get(5.3),['a',0])
  eq(get(5.3,false),['c',.8])
  eq(idsOf({id:'a'}),['a'])
  eq(idsOf({id:'a',more:['b','c']}),['a','b','c'])
})
Deno.test('A running lower queue advances by the inserted ad duration',()=>{
  const c={start:5,end:7,banner:{at:.5,duration:1.2,pauseBottom:false}}
  eq(locate(items,bottomClock(c,6)-5).item.id,'c')
  c.banner.pauseBottom=true
  eq(locate(items,bottomClock(c,6)-5).item.id,'a')
})
