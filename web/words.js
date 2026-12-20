import { clamp, seconds } from './core.js'
import { clipLength, atPause } from './placement.js'

export const defaultsCC = split => ({
  enabled:true, language:'ru', size:6.4, y:split, color:'#ffe240', baseColor:'#ffffff', upper:true, count:3, lines:[]
})
export const phrase = line => line.words.map(w=>w.text).join(' ')
export const intersects = (a,b) => a.end>b.start && a.start<b.end
export const tokensOf = text => text.match(/\S+/g)||[]
export function wordColor(word,cc,active) {
  if (active && (!word.color || word.highlight)) return cc.color
  return word.color||cc.baseColor||'#ffffff'
}

// Keep explicit styles on unchanged words when text is inserted or removed.
export function alignColors(oldWords,newWords,colors) {
  if (!colors?.some(Boolean)) return []
  if (oldWords.length===newWords.length) return [...colors]
  const out=Array(newWords.length).fill(null)
  let front=0, i=oldWords.length-1, j=newWords.length-1
  while (front<=i && front<=j && oldWords[front]===newWords[front]) {
    out[front]=colors[front]||null
    front++
  }
  while (i>=front && j>=front && oldWords[i]===newWords[j]) out[j--]=colors[i--]||null
  return out
}

// Speech lives on the original timeline. Titles live on the rendered clip's
// timeline, which also includes time spent in the banner.
export function elapsed(clip,player) {
  const b=clip.banner
  // Browsers truncate a seek to whole microseconds, including values
  // such as 2.3 - 1.1 which are slightly below the target as doubles.
  const t=player.pos-clip.start+(b?(player.inPause?player.insert.currentTime:player.passed?b.duration:0):0)
  return Math.round(t*100000)/100000
}
export function locationAt(clip,t) {
  t=clamp(t,0,clipLength(clip))
  const b=clip.banner
  if (!b || t<b.at) return {pos:clip.start+t}
  if (t<b.at+b.duration) return {pos:atPause(clip),insert:t-b.at}
  return {pos:clip.start+t-b.duration,passed:true}
}

export function lineAt(lines,t) {
  let lo=0, hi=lines.length
  while (lo<hi) {
    const mid=(lo+hi)>>1
    if (lines[mid].start<=t) lo=mid+1
    else hi=mid
  }
  return lo && lines[lo-1].end>t ? lines[lo-1] : null
}
export function currentWord(line,t) {
  let i=0
  while (i+1<line.words.length && line.words[i+1].at<=t) i++
  return i
}

export function editLine(text,start,end,original) {
  const tokens=tokensOf(text).slice(0,120)
  if (!tokens.length || !(end>start)) return null
  const keep=original?.words.length===tokens.length
  const inks=original?alignColors(original.words.map(w=>w.text),tokens,original.words.map(w=>
    w.color?{color:w.color,highlight:!!w.highlight}:null)):[]
  const weights=tokens.map(t=>Math.max(2,t.length))
  const total=weights.reduce((a,b)=>a+b,0)
  let length=0
  const words=tokens.map((text,i)=>{
    const pct=keep?(original.words[i].at-original.start)/(original.end-original.start):length/total
    const at=i===0?start:clamp(start+pct*(end-start),start,end)
    length+=weights[i]
    return {text,at,...inks[i]}
  })
  return {start,end,words}
}

// Trim the text together with the time when replacing only part of a transcript.
export function sliceLine(line,start,end) {
  start=Math.max(start,line.start)
  end=Math.min(end,line.end)
  if (end-start<.005) return null
  const i=currentWord(line,start)
  const words=line.words.slice(i).filter(w=>w.at<end).map(w=>({...w,at:Math.max(start,w.at)}))
  if (!words.length) return null
  return {start,end,words}
}

export function replaceRanges(lines,ranges,incoming) {
  let kept=lines
  for (const r of ranges) {
    kept=kept.flatMap(l=>intersects(l,r)
      ? [sliceLine(l,l.start,r.start),sliceLine(l,r.end,l.end)].filter(Boolean) : [l])
  }
  return [...kept,...incoming].sort((a,b)=>a.start-b.start)
}

// Respect natural pauses and sentence ends. Pad short utterances slightly
// without hiding the start of the next phrase.
export function groupWords(raw,count,ranges) {
  const lines=[]
  let index=0
  for (const range of ranges) {
    let line=null
    const first=lines.length
    while (index<raw.length) {
      const [from,until,word,ink]=raw[index],mid=(from+until)/2
      if (mid>=range.end) break
      index++
      const text=word.trim()
      if (mid<range.start || !text) continue
      const end=clamp(until,range.start,range.end)
      const at=Math.max(range.start,Math.min(from,end),lines.at(-1)?.words.at(-1).at||0)
      if (at>=range.end) continue
      if (line && (line.words.length>=count || at-line.end>.46 ||
          /[.!?…][»"”)]?$/.test(line.words.at(-1).text) || phrase(line).length+text.length>31)) line=null
      if (!line) {
        const last=lines.length>first?lines.at(-1):null
        if (last && last.start<at) last.end=Math.min(at,last.end+.07,range.end)
        if (last && last.start>=at) line=last
        else {
          line={start:at,end:at,words:[]}
          lines.push(line)
        }
      }
      line.words.push({at,text,...ink})
      line.end=Math.min(range.end,Math.max(line.end,end,at+.035))
    }
    if (line) line.end=Math.min(range.end,line.end+.07)
  }
  return lines.filter(l=>l.end>l.start)
}

export function regroup(lines,count,duration) {
  const raw=lines.flatMap(l=>l.words.map((w,i)=>[w.at,l.words[i+1]?.at||l.end,w.text,
    w.color?{color:w.color,highlight:!!w.highlight}:null]))
  return groupWords(raw,count,[{start:0,end:duration}])
}

export function parseSubtitles(input,duration) {
  const lines=[]
  for (const block of input.replace(/\r/g,'').trim().split(/\n[ \t]*\n+/)) {
    const rows=block.split('\n')
    const i=rows.findIndex(r=>r.includes('-->'))
    if (i<0) continue
    const [a,b]=rows[i].trim().split(/\s*-->\s*/)
    const start=seconds(a), end=Math.min(duration,seconds(b.split(/\s+/)[0]))
    const text=rows.slice(i+1).join(' ').replace(/<[^>]+>/g,'').replace(/&lt;/g,'<')
      .replace(/&gt;/g,'>').replace(/&amp;/g,'&').trim()
    if (text.length>400) throw Error('В файле слишком длинная фраза. Разделите её на части.')
    const line=editLine(text,start,end)
    if (line) lines.push(line)
  }
  if (!lines.length) throw Error('Нет подходящих фраз. Проверьте формат SRT или VTT и время исходника.')
  lines.sort((a,b)=>a.start-b.start)
  for (let i=1;i<lines.length;i++) {
    if (lines[i-1].end>lines[i].start) throw Error('В файле есть пересекающиеся фразы. Проверьте их время.')
  }
  return lines
}

function stamp(t) {
  const n=Math.round(t*1000)
  return [Math.floor(n/3600000),Math.floor(n/60000)%60,Math.floor(n/1000)%60].map(s=>String(s).padStart(2,'0')).join(':')+','+String(n%1000).padStart(3,'0')
}
export function toSrt(lines,clip) {
  const output=[]
  const pause=clip.banner?atPause(clip):Infinity
  function append(text,a,b,gap=0) {
    if (b-a<.001) return
    output.push([output.length+1,stamp(a-clip.start+gap)+' --> '+stamp(b-clip.start+gap),text].join('\r\n'))
  }
  for (const line of lines) {
    if (!intersects(line,clip)) continue
    const a=Math.max(clip.start,line.start), b=Math.min(clip.end,line.end)
    append(phrase(line),a,Math.min(pause,b))
    if (b>pause) append(phrase(line),Math.max(a,pause),b,clip.banner.duration)
  }
  return output.join('\r\n\r\n')+'\r\n'
}

let ctx
function measure(text) {
  if (!ctx) {
    ctx=document.createElement('canvas').getContext('2d')
    ctx.font='bold 100px Arial, sans-serif'
  }
  return ctx.measureText(text).width/100
}
export function layoutLine(line,cc,dims,metric=measure) {
  const words=cc.upper?line.words.map(w=>({...w,text:w.text.toUpperCase()})):line.words
  const tokens=words.map(w=>w.text), maxWidth=dims.width*.92
  let font=dims.width*cc.size/100, breakAt=0
  let extent=metric(tokens.join(' '))
  if (extent*font>maxWidth) {
    for(let i=1;i<tokens.length;i++) {
      const w=Math.max(metric(tokens.slice(0,i).join(' ')),metric(tokens.slice(i).join(' ')))
      if (w<extent) {extent=w;breakAt=i}
    }
    font=Math.min(font,maxWidth/extent)
  }
  return {...line,words,breakAt,font}
}
export function compileCaptions(cc,dims,chosen) {
  if (!cc?.enabled) return null
  const lines=cc.lines.filter(l=>chosen.some(c=>intersects(c,l))).map(l=>layoutLine(l,cc,dims))
  return lines.length?{lines,y:cc.y,color:cc.color,baseColor:cc.baseColor||'#ffffff'}:null
}
export function layoutText(t,dims,metric=measure) {
  const maxWidth=dims.width*.95, maxHeight=dims.height*.96
  let font=t.size*dims.width/100
  const rows=[]
  for (const para of t.text.split('\n')) {
    let row=''
    for (const word of para.trim().split(/\s+/)) {
      if (row && metric(row+' '+word)*font>maxWidth && rows.length<49) { rows.push(row);row='' }
      row+=(row?' ':'')+word
    }
    if (rows.length<50) rows.push(row||' ')
    else rows[49]+=' '+row
  }
  const extent=Math.max(1,...rows.map(metric))
  font=Math.min(font,maxWidth/extent,maxHeight/(1.14*rows.length))
  const dx=Math.min(50,(extent+.22)*font*50/dims.width)
  const dy=Math.min(50,(rows.length*1.14+.15)*font*50/dims.height)
  return {rows,font,x:clamp(t.x,dx,100-dx),y:clamp(t.y,dy,100-dy),color:t.color,colors:t.colors,outline:t.outline}
}
export function compileTexts(clip,dims) {
  const length=clipLength(clip)
  return (clip.texts||[]).filter(t=>t.text.trim() && t.start<length && t.end>t.start)
    .map(t=>({...layoutText(t,dims),start:t.start,end:Math.min(length,t.end)}))
}
