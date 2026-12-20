import { $,clamp } from './core.js'
import { tokensOf, lineAt, intersects } from './words.js'

const palette=['#ffffff','#ffe240','#ffab3d','#ff554a','#ff5eae','#c28cff','#776aff','#53a5ff',
  '#54e2ff','#42f0cb','#7bea66','#ccff4b','#e2c998','#b6c0d0','#647386','#151521']

export function titleWords(el,rows,colors) {
  const full=rows.join('\n')
  if (!colors?.some(Boolean)) {el.textContent=full;return}
  const out=document.createDocumentFragment()
  let i=0
  for (const token of full.split(/(\s+)/)) {
    if (!token || /^\s+$/.test(token)) {out.append(token);continue}
    const word=document.createElement('span')
    word.textContent=token
    const color=colors[i++]
    if (color) word.style.color=color
    out.append(word)
  }
  el.replaceChildren(out)
}
export class WordPalette {
  constructor(editor) {
    this.editor=editor
    for (const c of palette) {
      const button=document.createElement('button')
      button.style.setProperty('--swatch',c)
      button.title=c
      button.setAttribute('aria-label',c)
      button.onclick=()=>this.set(c)
      $('inkSwatches').append(button)
    }
    $('ccInk').onclick=()=>this.open()
    $('textInk').onclick=()=>this.open()
    $('inkBack').onclick=()=>editor.setTab(editor.tab)
    $('inkColor').oninput=e=>this.set(e.target.value)
    $('inkHex').onfocus=e=>e.target.select()
    $('inkHex').onkeydown=e=>{if(e.key==='Enter') e.target.blur()}
    $('inkHex').onchange=e=>{
      const value=e.target.value.replace(/^#/,'').trim()
      if (/^[\da-f]{6}$/i.test(value)) this.set('#'+value.toLowerCase())
      else {this.refresh();editor.hint('Введите шесть знаков, например #FFE240.',true)}
    }
    $('inkKeep').onchange=e=>{
      if (!this.cc) return
      this.item.words[this.index].highlight=!e.target.checked
      this.refresh()
    }
    $('inkClear').onclick=()=>this.set(null)
    $('inkClearAll').onclick=()=>{
      if (this.cc) for(const w of this.item.words) {delete w.color;delete w.highlight}
      else this.item.colors=[]
      this.refresh()
    }
  }
  open(line) {
    const e=this.editor
    e.player.pause()
    this.cc=e.tab==='cc'
    if (this.cc) {
      const visible=e.cc.lines.filter(l=>intersects(l,e.clip))
      this.item=line || lineAt(visible,e.player.pos) || visible.find(l=>l.start>=e.player.pos) || visible.at(-1)
      if (!this.item) return e.hint('Сначала распознайте речь или добавьте фразу.',true)
      this.tokens=this.item.words.map(w=>w.text)
    } else {
      this.item=e.selected
      this.tokens=tokensOf(this.item.text)
      if (!this.tokens.length) return e.hint('Сначала напишите текст.',true)
      if (!this.item.colors) this.item.colors=[]
      if (e.now<this.item.start || e.now>=this.item.end) e.seek(this.item.start)
    }
    this.index=0
    $('ccPanel').hidden=$('textPanel').hidden=true
    $('inkPanel').hidden=false
    $('inkPanel').scrollTop=0
    $('inkKeepRow').hidden=!this.cc
    $('inkWords').replaceChildren()
    this.tokens.forEach((text,i)=>{
      const b=document.createElement('button')
      b.textContent=text
      b.onclick=()=>this.select(i)
      $('inkWords').append(b)
    })
    this.select(0)
  }
  select(i) {
    const e=this.editor
    this.index=i
    if (this.cc) e.player.seek(clamp(this.item.words[i].at,e.clip.start,e.clip.end))
    else if (e.now<this.item.start || e.now>=this.item.end) e.seek(this.item.start)
    this.refresh()
  }
  set(color) {
    if (this.cc) {
      const word=this.item.words[this.index]
      if (color) {
        word.color=color
        word.highlight=!$('inkKeep').checked
      } else {
        delete word.color
        delete word.highlight
      }
    } else this.item.colors[this.index]=color
    this.refresh()
  }
  refresh() {
    const {index:i,editor:e}=this
    const base=this.cc?e.cc.baseColor||'#ffffff':this.item.color
    const colors=this.cc?this.item.words.map(w=>w.color):this.item.colors
    const current=colors[i]||base
    $('inkColor').value=current
    $('inkHex').value=current.toUpperCase()
    $('inkClear').disabled=!colors[i]
    $('inkClearAll').disabled=!colors.some(Boolean)
    if (this.cc) $('inkKeep').checked=!this.item.words[i].highlight
    Array.from($('inkWords').children).forEach((el,k)=>{
      const c=colors[k]||base
      el.style.setProperty('--word',c)
      el.setAttribute('aria-pressed',String(i===k))
      el.title=this.tokens[k]+' · '+c
    })
    for (const b of $('inkSwatches').children) b.setAttribute('aria-pressed',String(b.title===current.toLowerCase()))
    if (this.cc && !e.cc.enabled) e.hint('Включите «Показывать», чтобы видеть субтитры в кадре.',true)
    else e.hint('Слово '+(i+1)+' из '+this.tokens.length+' · '+(colors[i]?'Свой цвет':'Общий цвет'))
    if (this.cc) e.rows.get(this.item)?.querySelector('.cc-palette')?.classList.toggle('has-color',colors.some(Boolean))
    e.paint()
  }
}
