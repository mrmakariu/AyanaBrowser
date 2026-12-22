'use strict'
let dragTab=null
function endTabDrag(e,commit){
 const d=dragTab
 if(!d)return
 dragTab=null
 if(d.node.hasPointerCapture(d.pointer))d.node.releasePointerCapture(d.pointer)
 d.node.classList.remove('moving')
 d.ghost?.remove()
 d.mark?.remove()
 if(!d.ghost)return
 const swallow=ev=>{ev.preventDefault();ev.stopImmediatePropagation()}
 document.addEventListener('click',swallow,true)
 setTimeout(()=>document.removeEventListener('click',swallow,true),40)
 if(commit){
  if(d.out)post('detach',d.id)
  else if(d.to&&d.to!==d.id)post('move',d.id,d.to,{after:d.after})
 }
}
document.addEventListener('pointerdown',e=>{
 const node=e.target.closest('.tab')
 if(!node||e.button!==0||e.target.closest('button')||e.pointerType==='touch')return
 dragTab={node,id:node.dataset.id,x:e.clientX,y:e.clientY,pointer:e.pointerId,vertical:!!node.closest('#vertical')}
 node.setPointerCapture(e.pointerId)
})
let tileMove=null
document.addEventListener('dragstart',e=>{
 const item=e.target.closest('#quick [draggable=true]')
 if(!item)return
 tileMove=item;e.dataTransfer.setData('text/plain',item.dataset.v)
 e.dataTransfer.effectAllowed='move';item.classList.add('inTransit')
})
function clearOver(){document.querySelector('.moveOver')?.classList.remove('moveOver')}
document.addEventListener('dragover',e=>{
 if(!tileMove)return
 const dest=e.target.closest('#quick [draggable=true]')
 clearOver()
 if(dest&&dest!==tileMove){e.preventDefault();e.dataTransfer.dropEffect='move';dest.classList.add('moveOver')}
})
document.addEventListener('drop',e=>{
 if(!tileMove)return
 e.preventDefault()
 const dest=e.target.closest('#quick [draggable=true]')
 if(dest&&dest!==tileMove)post('quickMove',tileMove.dataset.v,dest.dataset.v)
})
document.addEventListener('dragend',()=>{clearOver();tileMove?.classList.remove('inTransit');tileMove=null})
function paneKey(){
 return 'width.'+panel+($('#drawer').classList.contains('musicWide')?'.expanded':panel==='extensionView'?'.'+extMode:'')
}
function restorePaneSize(){
 const saved=Number(g(paneKey()))
 $('#drawer').style.width=saved>0?saved+'px':''
 $('#paneGrip').title=t('Перетащите для изменения ширины · двойной щелчок для сброса','Drag to resize · double click to reset')
}
function allowResize(id,vertical){
 const grip=document.getElementById(id),el=document.getElementById(vertical?'vertical':'drawer')
 let drag
 const direction=()=>vertical||el.classList.contains('leftDrawer')?1:-1
 const key=()=>vertical?'width.vertical':paneKey()
 function size(px){
  el.style.width=px==null?'':Math.max(vertical?120:panel==='shortsSide'?180:270,Math.min(innerWidth*(vertical?.45:.88),Math.round(px)))+'px'
  layout()
 }
 function remember(){
  D.prefs[key()]=el.style.width.replace('px','');post('pref',D.prefs[key()],key())
 }
 grip.onpointerdown=e=>{
  if(e.button)return
  e.preventDefault();drag={x:e.clientX,w:panel==='shortsSide'&&!vertical?parseFloat(getComputedStyle(el).width):el.offsetWidth};grip.setPointerCapture(e.pointerId)
 }
 grip.onpointermove=e=>{if(drag)size(drag.w+(e.clientX-drag.x)*direction())}
 grip.onlostpointercapture=()=>{if(drag){drag=null;remember()}}
 grip.ondblclick=()=>{size(null);remember()}
 grip.onkeydown=e=>{
  if(!['ArrowLeft','ArrowRight','Home'].includes(e.key))return
  e.preventDefault();size(e.key==='Home'?null:el.offsetWidth+direction()*(e.key==='ArrowRight'?16:-16));remember()
 }
}
allowResize('paneGrip',false);allowResize('tabGrip',true)
document.addEventListener('pointerdown',e=>{
 if(!panel||e.target.closest('#drawer'))return
 const button=e.target.closest('[data-panel],[data-cmd]')
 if(button&&e.button===0&&(button.dataset.panel||['panel','openExt','openOptions','telegram','openMessages'].includes(button.dataset.cmd)))return
 show()
},true)
function leaveTab(node,rect,vertical){
 if(!rect?.width||!rect.height)return
 const ghost=node.cloneNode(true)
 ghost.removeAttribute('data-id');ghost.removeAttribute('data-cmd')
 ghost.className='departed';ghost.setAttribute('aria-hidden','true');ghost.inert=true
 Object.assign(ghost.style,{left:rect.x+'px',top:rect.y+'px',width:rect.width+'px',height:rect.height+'px'})
 document.body.append(ghost)
 const exit=ghost.animate([
  {opacity:.94,transform:'none',clipPath:'inset(0 round 9px)'},
  {opacity:.67,offset:.46,transform:'scale(.94)',clipPath:'inset(0 5% round 12px)'},
  {opacity:0,transform:vertical?'translateX(-22px) scale(.75)':'translateY(-13px) scale(.74)',clipPath:'inset(42% 48% round 15px)'}
 ],{duration:208,easing:'ease-in',fill:'forwards'})
 exit.onfinish=exit.oncancel=()=>ghost.remove()
}
document.addEventListener('pointermove',e=>{
 const d=dragTab
 if(!d||e.pointerId!==d.pointer)return
 if(!d.ghost){
  if(Math.hypot(e.clientX-d.x,e.clientY-d.y)<6)return
  endPreview()
  d.node.classList.add('moving')
  d.ghost=document.createElement('div');d.ghost.className='dragLabel'
  d.mark=document.createElement('div');d.mark.className='dropMark'
  document.body.append(d.ghost,d.mark)
 }
 const lane=$(d.vertical?'#vertical':'#horizontal'),box=lane.getBoundingClientRect()
 const pos=d.vertical?e.clientY:e.clientX
 d.out=e.clientX<0||e.clientY<0||e.clientX>innerWidth||e.clientY>innerHeight||
  (d.vertical?e.clientX>box.right+32||e.clientX<box.left-32:e.clientY>box.bottom+35)
 d.ghost.textContent=d.out?t('↗  В новое окно','↗  Move to a new window'):title(S.tabs.find(x=>x.id===d.id)||{})
 Object.assign(d.ghost.style,{left:Math.max(4,Math.min(innerWidth-210,e.clientX+10))+'px',top:Math.max(3,Math.min(innerHeight-40,e.clientY+12))+'px'})
 d.mark.hidden=d.out
 if(d.out)return
 const start=d.vertical?'top':'left',end=d.vertical?'bottom':'right'
 if(pos<box[start]+24||pos>box[end]-24)lane[d.vertical?'scrollTop':'scrollLeft']+=pos<box[start]+24?-22:22
 const tabs=[...lane.querySelectorAll('.tab')]
 const target=tabs.find(el=>el.getBoundingClientRect()[end]>=pos)||tabs.at(-1)
 if(!target)return
 const r=target.getBoundingClientRect()
 d.to=target.dataset.id;d.after=pos>(r[start]+r[end])/2
 const edge=r[d.after?end:start]-1
 Object.assign(d.mark.style,{left:(d.vertical?r.left:edge)+'px',top:(d.vertical?edge:r.top)+'px',width:(d.vertical?r.width:3)+'px',height:(d.vertical?3:r.height)+'px'})
})
document.addEventListener('pointerup',e=>endTabDrag(e,true))
document.addEventListener('pointercancel',e=>endTabDrag(e,false))
document.addEventListener('keydown',e=>{if(e.key==='Escape')endTabDrag(e,false)})
window.addEventListener('blur',e=>endTabDrag(e,false))
let noteId='',noteRead=false
function noteSet(){
 return [{id:'',title:t('Быстрые записи','Scratchpad'),text:D.note||''},...(D.documents||[])]
}
function noteCurrent(){return noteSet().find(d=>d.id===noteId)||noteSet()[0]}
function mdInline(s){
 return s.split(/(\[\[[^\]\n]{1,100}\]\]|`[^`]+`)/g).map(w=>{
  if(w.startsWith('[[')&&w.endsWith(']]'))return btn(w.slice(2,-2),'doc.link',w.slice(2,-2),'wiki')
  if(w.startsWith('`')&&w.endsWith('`'))return '<code>'+esc(w.slice(1,-1))+'</code>'
  return esc(w).replace(/\*\*([^*\n]+)\*\*/g,'<b>$1</b>').replace(/(^|\s)#([\p{L}\d_-]+)/gu,'$1<span class="tag">#$2</span>')
 }).join('')
}
function renderNote(value){
 let code=false
 return value.split('\n').map((line,i)=>{
  if(line.startsWith('```')){code=!code;return ''}
  if(code)return '<code class="literal">'+esc(line)+'</code>'
  const h=line.match(/^(#{1,4}) (.*)/),task=line.match(/^- \[([ xX])\] (.*)/)
  if(h)return '<div class="mdTitle" style="font-size:'+(26-h[1].length*3)+'px">'+mdInline(h[2])+'</div>'
  if(task)return `<label><input type="checkbox" data-line="${i}" ${task[1]===' '?'':'checked'}> ${mdInline(task[2])}</label>`
  if(line.startsWith('> '))return '<blockquote>'+mdInline(line.slice(2))+'</blockquote>'
  return '<div>'+ (mdInline(line.replace(/^[-*] /,'• '))||'<br>')+'</div>'
 }).join('')
}
function notebook(){
 const doc=noteCurrent(),items=noteSet(),back=items.filter(x=>x.id!==doc.id&&x.text.includes('[['+doc.title+']]'))
 return `<div class="line">${field('mdFilter',t('Поиск заметок и #тегов','Notes and #tags'))}${b('plus','doc.new',t('Новая заметка','New note'))}</div>
 <div id="mdList">${items.map(x=>row(x.id===doc.id?'check':'notebook-pen',x.title||t('Без названия','Untitled'),'doc.pick',x.id)).join('')}</div>
 <div class="line">${doc.id?field('mdName',t('Заголовок','Title'),doc.title):'<strong class="grow">'+esc(doc.title)+'</strong>'}
 ${btn(noteRead?t('Изменить','Edit'):t('Читать','Read'),'doc.read','','soft')+ (doc.id?b('trash','doc.delete',t('Удалить','Delete'),doc.id):'')}</div>
 ${noteRead?'<article id="mdPreview">'+renderNote(doc.text)+'</article>':`<textarea class="field" rows="12" maxlength="100000" id="mdText" placeholder="# Markdown&#10;- [ ] ${t('Задача','Task')}&#10;[[Указатель]] · #tag">${esc(doc.text)}</textarea>`}
 ${back.length?h(t('Обратные ссылки','Backlinks'))+back.map(x=>row('arrow-left',x.title,'doc.pick',x.id)).join(''):''}`
}
function writeDoc(doc){
 if(doc.id)post('writeDoc',doc.text,doc.id,{title:doc.title})
 else{D.note=doc.text;post('note',doc.text);document.querySelectorAll('.note').forEach(x=>x.value=doc.text)}
}
function noteAction(action,id){
 let fresh=action==='new'
 if(action==='delete'){post('deleteDoc','',id);return}
 if(action==='link'){
  const found=noteSet().find(d=>d.title===id)
  if(found)noteId=found.id
  else fresh=true
 }
 if(fresh){
  const doc={id:crypto.randomUUID(),title:id||t('Новая заметка','New note'),text:''}
  ;(D.documents??=[]).unshift(doc);noteId=doc.id;writeDoc(doc);noteRead=false
 }
 if(action==='pick')noteId=id
 if(action==='read')noteRead=!noteRead
 drawPanel(true)
 if(fresh)$('#mdName')?.select()
}
document.addEventListener('input',e=>{
 const el=e.target
 if(el.id==='mdFilter'){
  const docs=noteSet()
  document.querySelectorAll('#mdList button').forEach((x,i)=>x.hidden=!(docs[i].title+' '+docs[i].text).toLowerCase().includes(el.value.toLowerCase()))
 }
 if(el.id==='mdText'||el.id==='mdName'){
  const doc=noteCurrent()
  if(el.id==='mdText')doc.text=el.value
  else{
   doc.title=el.value
   const label=$('#mdList button[data-v="'+doc.id+'"] span')
   if(label)label.textContent=doc.title
  }
  writeDoc(doc)
 }
 if(el.matches('#mdPreview [data-line]')){
  const doc=noteCurrent(),lines=doc.text.split('\n'),i=Number(el.dataset.line)
  lines[i]=lines[i].replace(/^- \[.\]/,el.checked?'- [x]':'- [ ]')
  doc.text=lines.join('\n');writeDoc(doc)
 }
})
