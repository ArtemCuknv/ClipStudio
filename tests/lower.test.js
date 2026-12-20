import {arrange, bottomAt} from '../web/queue.js'
import {adjustLower,endOf,lowerIndex,lowerLength,lowerPosition,lowerTime,
  onePass,placeLower,recutLower,restoreLower,snapLower,splitLower,swapLower,visibleLower} from '../web/lower.js'
import {defaults,makeClips} from '../web/core.js'
import {forExport} from '../web/placement.js'
import {bannerDraft} from '../web/pause.js'

function eq(actual,expected) {
  const json=x=>JSON.stringify(x,(_,v)=>typeof v==='number'?Math.round(v*1e6)/1e6:v)
  if (json(actual)!==json(expected)) throw Error('Expected '+json(expected)+' but got '+json(actual))
}
const files=arrange([{id:'a',duration:10},{id:'b',duration:6.5},{id:'a',duration:10}])
const piece=(id,at,duration,offset=0)=>({id,at,offset,duration})
const clip={start:5,end:35,lower:[piece('a',1,5,3),piece('b',6,2),piece('a',10,3,7)]}
const at=(t,c=clip)=>{
  const choice=bottomAt(files,c,t)
  return choice?[choice.item.id,choice.local]:null
}

Deno.test('First launch plays the example once and leaves the remaining five seconds empty',()=>{
  const project=defaults(), demo=[{id:project.bottom.id,duration:10}]
  restoreLower(project,demo)
  const c=project.clips[0]
  eq(c.lower,[piece('demo-balls',0,10)])
  eq(bottomAt(demo,c,9.98).local,9.98)
  for (const t of [10,10.02,14.9,15]) eq(bottomAt(demo,c,t),null)
  eq(forExport(c,null).lower,c.lower)
})

Deno.test('Opening a legacy project consumes each file once across fragments and survives reload',()=>{
  for (const loop of [true,false]) {
    const project={loop,offset:8,clips:[{start:2,end:6},{start:12,end:20},{start:22,end:30}]}
    restoreLower(project,files.slice(0,2))
    eq(project.clips.map(c=>c.lower),[
      [piece('a',0,2,8),piece('b',2,2)],[piece('b',0,4.5,2)],[]])
    eq('loop' in project || 'offset' in project,false)
    const saved=structuredClone(project)
    restoreLower(project,files.slice(0,2))
    eq(project,saved)
  }
})

Deno.test('Preserve hand-placed and intentionally empty tracks when moving off the old mode switch',()=>{
  const previous={loop:true,clips:[
    {...clip,lower:[],savedLower:clip.lower},{...clip},{start:2,end:15,savedLower:clip.lower},
    {start:3,end:6,savedLower:[]}
  ]}
  restoreLower(previous,files)
  eq(previous.clips.map(c=>c.lower),[[],clip.lower,clip.lower,[]])
  eq(previous.clips.some(c=>'savedLower' in c),false)
})

Deno.test('Re-cut keeps source times and gaps across fragment boundaries without restarting',()=>{
  const clips=makeClips(24,6)
  eq(recutLower([{start:0,end:15,lower:[piece('a',0,10)]}],clips),true)
  eq(clips.map(c=>c.lower),[[piece('a',0,6)],[piece('a',0,4,6)],[],[]])
  const finer=makeClips(24,4)
  eq(recutLower(clips,finer),true)
  eq(finer.map(c=>c.lower),[[piece('a',0,4)],[piece('a',0,2,4),piece('a',2,2,6)],[piece('a',0,2,8)],[],[],[]])
  eq(at(2,finer[2]),null)
  eq(at(0,finer[3]),null)
})

Deno.test('Re-cut preserves absolute placement and omits the time of removed moving banners',()=>{
  const main={start:3,end:10,banner:{at:2,duration:1,pauseBottom:false},lower:[piece('a',1,5,2)]}
  const parts=makeClips(12,6)
  eq(recutLower([main],parts),true)
  eq(parts.map(c=>c.lower),[[piece('a',4,1,2),piece('a',5,1,4)],[piece('a',0,2,5)]])
  main.banner.pauseBottom=true
  const held=makeClips(12,6)
  eq(recutLower([main],held),true)
  eq(held.map(c=>c.lower),[[piece('a',4,2,2)],[piece('a',0,3,4)]])
})

Deno.test('Placing files in order uses each source entry only once, including any initial offset',()=>{
  eq(onePass(files,8,15),[piece('a',0,2,8),piece('b',2,6.5),piece('a',8.5,6.5)])
  eq(onePass(files,12,100),[piece('b',0,4.5,2),piece('a',4.5,10)])
  eq(onePass([],0,10),[])
  eq(onePass(files,10,3),[piece('b',0,3)])
})

Deno.test('Playback only shows placed cuts, never filling gaps from the file library',()=>{
  eq(at(-1),null)
  eq(at(0),null)
  eq(at(1),['a',3])
  eq(at(5.5),['a',7.5])
  eq(at(6),['b',0])
  eq(at(8),null)
  eq(at(10),['a',7])
  eq(at(13),null)
  eq(at(28),null)
  eq(at(0,{...clip,lower:[]}),null)
  eq(at(2,{...clip,lower:[piece('missing',0,3)]}),null)
  eq(at(2,{start:5,end:35}),null)
  eq(at(20,{start:5,end:35}),null)
  eq(lowerIndex([],1),-1)
})

Deno.test('Inserting preserves both unaffected sides, including the right-side source offset',()=>{
  const original=[piece('a',1,7,2)]
  const next=placeLower(original,piece('b',3,2))
  eq(next,[piece('a',1,2,2),piece('b',3,2),piece('a',5,3,6)])
  eq(original,[piece('a',1,7,2)])
  eq(placeLower(next,piece('b',2,4,1),1),[piece('a',1,1,2),piece('b',2,4,1),piece('a',6,2,7)])
  eq(placeLower(next,piece('a',8,2)),[...next,piece('a',8,2)])
})

Deno.test('Left, right, source and position edits respect source and timeline limits',()=>{
  const p=piece('a',4,4,1)
  const edit=(key,value)=>adjustLower(p,key,value,10,12)
  eq(edit('left',2),piece('a',3,5))
  eq(edit('left',6),piece('a',6,2,3))
  eq(edit('duration',22),piece('a',4,8,1))
  eq(edit('duration',0),piece('a',4,.04,1))
  eq(edit('offset',8),piece('a',4,2,8))
  eq(edit('at',1),piece('a',1,4,1))
  eq(edit('at',10),piece('a',10,2,1))
  eq(adjustLower(piece('a',0,10),'at',2,10,10),piece('a',2,8))
})

Deno.test('Snapping, splitting, reusing and removing pieces keep source timing',()=>{
  eq(snapLower(clip.lower,1,'at',7.97,30,1,.1),8)
  eq(snapLower(clip.lower,1,'duration',3.98,30,1,.1),4)
  eq(snapLower(clip.lower,0,'left',1.97,30,2,.1),2)
  eq(snapLower(clip.lower,0,'left',1.5,30,2,.1),1.5)
  eq(splitLower(clip.lower,0,1.001),null)
  const parts=splitLower(clip.lower,0,3)
  eq(parts,[piece('a',1,2,3),piece('a',3,3,5),...clip.lower.slice(1)])
  eq(at(3,{...clip,lower:parts}),['a',5])
  parts.splice(0,1)
  eq(at(2,{...clip,lower:parts}),null)
})

Deno.test('Trimming the main selection clips the export without mutating the saved edit',()=>{
  const shorter={...clip,end:12}
  eq(visibleLower(shorter),[piece('a',1,5,3),piece('b',6,1)])
  eq(forExport(shorter,{}).lower,visibleLower(shorter))
  eq(forExport({start:0,end:10,savedLower:clip.lower},{}),{start:0,end:10,lower:[]})
  eq(visibleLower({...shorter,end:35}),clip.lower)
  eq(clip.lower[1].duration,2)
})

Deno.test('Reordering neighbours retains both source cuts and the space between them',()=>{
  const swapped=swapLower(clip.lower,1,1)
  eq(swapped,[piece('a',1,5,3),piece('a',6,3,7),piece('b',11,2)])
  eq(swapLower(swapped,2,-1),clip.lower)
  eq(swapLower(clip.lower,0,-1),null)
  eq(swapLower(clip.lower,2,1),null)
})

Deno.test('A new banner holds the same lower cut through playback, seeking and export',()=>{
  const c={...clip,banner:{...bannerDraft(clip,5.5),id:'demo-banner',duration:6.5,aspect:16/9}}
  eq(c.banner.pauseBottom,true)
  eq(lowerLength(c),30)
  for (const t of [0,3,6.49,1]) eq(at(lowerTime(c,10.5,true,false,t),c),['a',7.5])
  eq(at(lowerTime(c,10.5,false,true),c),['a',7.5])
  eq(at(lowerTime(c,11,false,true),c),['b',0])
  const out=forExport(c,{width:720,height:1280})
  eq(out.banner.pauseBottom,true)
  eq(out.lower,c.lower)
})

Deno.test('Old banners pause by default once, keeping manual cuts and later switch changes',()=>{
  const project={clips:[
    {...clip,banner:{at:2,duration:5,pauseBottom:false}},
    {start:0,end:3,banner:{at:1,duration:5}}
  ]}
  restoreLower(project,files)
  eq(project.clips.map(c=>c.banner.pauseBottom),[true,true])
  eq(project.clips[0].lower,clip.lower)
  eq(project.clips[1].lower,[piece('a',0,3)])
  project.clips[0].banner.pauseBottom=false
  const saved=structuredClone(project)
  restoreLower(saved,files)
  eq(bannerDraft(saved.clips[0],0).pauseBottom,false)
  eq(lowerLength(saved.clips[0]),35)
})

Deno.test('Banner time maps in both directions when lower playback is enabled',()=>{
  const moving={...clip,banner:{at:2,duration:5,pauseBottom:false}}
  eq(lowerLength(moving),35)
  eq(lowerTime(moving,7,true,false,3),5)
  eq(lowerPosition(moving,5),{pos:7,insert:3})
  eq(lowerPosition(moving,7),{pos:7,passed:true})
  eq(lowerTime(moving,8,false,true,0),8)
  eq(lowerPosition(moving,8),{pos:8,passed:true})
  const held={...moving,banner:{...moving.banner,pauseBottom:true}}
  eq(lowerLength(held),30)
  eq(lowerTime(held,7,true,false,3),2)
  eq(lowerTime(held,8,false,true,0),3)
  eq(lowerPosition(held,8),{pos:13})
})

Deno.test('Repeated overwrite operations preserve a single ordered, non-overlapping lane',()=>{
  let lane=[]
  for (let i=0;i<200;i++) {
    const at=(i*17%250)/10,duration=(1+i*3%40)/10
    const next=piece(i%2?'a':'b',at,duration)
    lane=placeLower(lane,next)
    eq(lane[lowerIndex(lane,at+.05)],next)
    for (let j=0;j<lane.length;j++) {
      const p=lane[j]
      if (p.duration<=0 || p.offset<0 || (j && endOf(lane[j-1])>p.at+.000001))
        throw Error('Invalid lower timeline after edit '+i)
    }
  }
})
