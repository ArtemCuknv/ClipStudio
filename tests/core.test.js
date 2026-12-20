import { time, seconds, sourceTime, youtubeTime, dimensions, makeClips } from '../web/core.js'

function eq(actual,expected) {
  if (JSON.stringify(actual)!==JSON.stringify(expected)) throw new Error(JSON.stringify({expected,actual}))
}

Deno.test('Time entry and rounding at minute/hour boundaries',()=>{
  eq(seconds('01:00:24,50'),3624.5)
  eq(seconds('5.27'),5.27)
  eq(seconds('.5'),.5)
  eq(time(3599.999),'01:00:00.00')
  eq(time(60.03),'01:00.03')
  for (const t of ['-1','1:92','3:60:09','0:','1:2:3:4','']) eq(Number.isNaN(seconds(t)),true)
})
Deno.test('Link timestamps',()=>{
  eq(youtubeTime('https://youtu.be/AbC_1234-56?t=1h02m6s'),3726)
  eq(youtubeTime('youtube.com/watch?v=AbC_1234-56&start=21'),21)
  eq(youtubeTime('https://www.youtube.com/shorts/AbC_1234-56#t=23.5'),23.5)
  eq(youtubeTime('https://youtu.be/AbC_1234-56?t=broken'),0)
})
Deno.test('Offset applies to first playback pass only',()=>{
  eq(sourceTime(10,10,9,10,true),9)
  eq(sourceTime(11,10,9,10,true),0)
  eq(sourceTime(22,10,9,10,true),1)
  eq(sourceTime(22,10,9,10,false),10)
})
Deno.test('Splits cover the entire input, including a short remainder',()=>{
  const parts=makeClips(3666,12)
  eq(parts.length,306)
  eq(parts.at(-1),{start:3660,end:3666})
  eq(makeClips(60,30),[{start:0,end:30},{start:30,end:60}])
  eq(makeClips(5.04,5),[{start:0,end:5.04}])
  eq(makeClips(5,0),[])
})
Deno.test('Frame sizes and both panes are even for H.264',()=>{
  eq(dimensions(1080,'9:16',45),{width:1080,height:1920,boundary:864})
  for (const width of [540,720,1080]) for (const ratio of ['9:16','4:5','1:1']) {
    for(let split=25;split<=75;split++){
      const {height,boundary} = dimensions(width,ratio,split)
      eq(height%2,0)
      eq(boundary%2,0)
      eq(boundary>0&&boundary<height,true)
    }
  }
})
