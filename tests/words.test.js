import { defaultsCC, elapsed, locationAt, editLine, sliceLine, replaceRanges, groupWords, regroup,
  lineAt, currentWord, phrase, parseSubtitles, toSrt, layoutLine, layoutText, compileCaptions, compileTexts,
  alignColors, wordColor, tokensOf } from '../web/words.js'

function eq(actual,expected) {
  if (JSON.stringify(actual)!==JSON.stringify(expected)) throw Error(JSON.stringify({expected,actual}))
}
const raw=[[0,.22,'Как'],[.22,.55,'это'],[.55,.97,'работает?'],[1.1,1.3,'Так.'],[2.2,2.4,'Пауза']]
Deno.test('Word overrides, highlights and manual corrections preserve color',()=>{
  const c=defaultsCC(45), l=editLine('Как это работает?',0,2)
  l.words[1].color='#ff0000'
  eq(wordColor(l.words[1],c,true),'#ff0000')
  l.words[1].highlight=true
  eq(wordColor(l.words[1],c,true),c.color)
  eq(wordColor(l.words[1],c,false),'#ff0000')
  const edited=editLine('Как это устроено?',0,2,l)
  eq(edited.words[1].color,'#ff0000')
  eq(regroup([edited],1,2)[1].words[0].color,'#ff0000')
  eq(alignColors(tokensOf('А Б В'),tokensOf('А плюс Б\nВ'),[null,'#ff0000','#00ff00']),
    [null,null,'#ff0000','#00ff00'])
})
Deno.test('Phrases break on pauses and punctuation, highlighting follows speech',()=>{
  const lines=groupWords(raw,4,[{start:0,end:2.4}])
  eq(lines.map(phrase),['Как это работает?','Так.','Пауза'])
  eq(currentWord(lineAt(lines,.22),.22),1)
  eq(currentWord(lineAt(lines,.6),.6),2)
  eq(lineAt(lines,1.7),null)
  eq(lineAt(lines,2.4),null)
  eq(regroup(lines,1,2.4).map(phrase),raw.map(w=>w[2]))
  eq(groupWords(raw,3,[{start:0,end:.55},{start:2,end:2.4}]).map(l=>l.end),[.55,2.4])
})
Deno.test('Correcting a phrase with equal word count keeps its timestamps',()=>{
  const l=groupWords(raw,3,[{start:0,end:1}])[0]
  const e=editLine('Как это устроено?',l.start,l.end,l)
  eq(e.words.map(w=>w.at),[0,.22,.55])
  eq(phrase(sliceLine(e,.22,.55)),'это')
  const cut=replaceRanges([l],[{start:.22,end:.55}],[editLine('всё',.22,.55)])
  eq(cut.map(phrase),['Как','всё','работает?'])
  eq(editLine(' ',0,2),null)
})
Deno.test('Titles use output time, captions use source time through a banner',()=>{
  const c={start:5,end:10,banner:{at:1.1,duration:3}}
  eq(elapsed(c,{pos:6.1,inPause:true,insert:{currentTime:1.199999}}),2.3)
  eq(elapsed(c,{pos:7,passed:true}),5)
  eq(locationAt(c,1),{pos:6})
  eq(locationAt(c,1.1),{pos:6.1,insert:0})
  eq(locationAt(c,5),{pos:7,passed:true})
  const lines=[editLine('Тест',4,7),editLine('За пределами',10.1,11)]
  const srt=toSrt(lines,c)
  eq(parseSubtitles(srt,8).map(l=>[l.start,l.end]),[[0,1.1],[4.1,5]])
  eq(parseSubtitles('WEBVTT\n\n00:01.100 --> 00:01.950 align:middle\n<i>Добрый</i> день',8).map(phrase),['Добрый день'])
})
Deno.test('Long words, line wrapping, explicit line breaks and edge bounds',()=>{
  const dims={width:1080,height:1920}
  const metric=s=>s.length*.6
  const cc=defaultsCC(45)
  const l=layoutLine(editLine('Солнечный замечательный вечер',0,2),cc,dims,metric)
  eq(l.breakAt>0,true)
  eq(l.words[0].text,'СОЛНЕЧНЫЙ')
  const t=layoutText({text:'А\nБ',size:10,x:0,y:100},dims,metric)
  eq(t.rows,['А','Б'])
  eq(t.x>0&&t.y<100,true)
  const w=layoutText({text:'А'.repeat(100),size:18,x:0,y:0},dims,metric)
  eq(w.font*60<=dims.width*.95+.001,true)
  eq(compileTexts({start:0,end:1,texts:[{start:2,end:3,text:'позже'}]},dims),[])
  eq(compileCaptions({...cc,enabled:false},dims,[]),null)
})
