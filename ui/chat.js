'use strict'
let chats={items:[],turns:[],active:''}, pendingChat=''
const drafts=new Map()
const currentChat=()=>chats.items.find(c=>c.id===chats.active)
const unnamed=()=>t('Новый чат','New chat')
const defaultServer='http://127.0.0.1:11434/v1/chat/completions'
function assistant(){
 return `<div class="line chatTools">
  <select id="chatPicker" class="field grow" aria-label="${t('Переключить чат','Switch chat')}"></select>
  ${b('plus','chatNew',unnamed(),'','sel')+b('pencil','renameChat',t('Переименовать','Rename'))+b('trash','chatDelete',t('Удалить чат','Delete chat'))+b('settings-2','chatSettings',t('Настройки ИИ','AI settings'))}</div>
  <div id="chatTitle" class="line" hidden><input class="field" maxlength="80" aria-label="${t('Название чата','Chat name')}">${b('check','saveChatName',t('Сохранить','Save'))+b('x','cancelChatName',t('Отмена','Cancel'))}</div>
  <div id="chatConfig" hidden>
   ${h(t('Подключение к ИИ','AI connection'))+p(t('Подойдёт локальный Ollama или сервер с API Chat Completions. Модель запускается отдельно.','Use a local Ollama server or a Chat Completions API. Run the model separately.'))}
   ${pref('endpoint','Chat Completions URL',defaultServer)+pref('model',t('Модель','Model'),'llama3.2')+pref('apiKey',t('Ключ API','API key'),'','password')+translateTarget()}
   ${p(t('Сервер получает сообщение и до 10 последних пар реплик этого чата. Текст сайтов передаётся только для пересказа, сравнения и перевода.','The server receives your message and up to 10 previous exchanges in this chat. Only summary, comparison and translation include page text.'))}
   ${btn(t('К переписке','Back to chat'),'chatSettings')}
  </div>
  <div id="conversation"><div id="transcript" role="log" aria-live="polite"></div>
  <div id="controlHint" class="small" hidden>${t('Одна команда за раз. Например, «найди джаз», «вкладка 2», «открой example.org». Если команда незнакома, её текст получит модель.','One action per message. Try “search jazz”, “tab 2” or “open example.org”. Unrecognized commands go to the model.')}</div><div id="composer">
   <textarea rows="2" id="question" maxlength="8000" placeholder="${t('Написать Аяне…','Message Ayana…')}" aria-label="${t('Сообщение','Message')}"></textarea>
   <div class="line"><select id="mode" class="grow" aria-label="${t('Режим','Mode')}">
    <option value="control">${t('Управление браузером','Browser control')}</option><option value="chat" selected>${t('Чат','Chat')}</option><option value="summary">${t('Пересказ страницы','Page summary')}</option><option value="compare">${t('Сравнить страницы','Compare pages')}</option><option value="translate">${t('Перевести страницу','Translate page')}</option></select>
    <button id="ask" class="primary" data-cmd="ask" disabled></button></div>
  </div>
  <button class="provider" data-cmd="chatSettings"></button></div>`
}
function welcome(){
 const season=seasonFor(new Date())
 const src=on('mascot',true)&&on('decor',true)?'thumb-'+(season||phase(new Date().getHours()))+'.webp':''
 return `<section class="hello">
  ${src?`<img src="${src}" alt="">`:''}
  <strong>${t('Привет, я Аяна!','Hi, I’m Ayana!')}</strong>
  <p>${t('О чём поговорим?','What’s on your mind?')}</p></section>`+
  [t('Помоги составить план на день','Help me plan my day'),t('Предложи идеи для проекта','Suggest ideas for a project'),t('Объясни простыми словами…','Explain in simple terms…')].map(q=>row('sparkles',q,'suggestChat',q)).join('')
}
function provider(){
 const el=$('.provider')
 if(!el)return
 let host=''
 try{host=new URL(g('endpoint',defaultServer)).hostname}catch{}
 el.textContent=[g('model','llama3.2'),host||t('Настроить ИИ','Configure AI'),S.guest?t('Гостевой чат','Guest chat'):''].filter(Boolean).join('  ·  ')
}
function syncChat(reset=false){
 if(panel!=='aya')return
 const id=chats.active,chat=currentChat(),busy=chat?.busy||pendingChat===id
 const picker=$('#chatPicker'),box=$('#transcript'),input=$('#question')
 update(picker,chats.items.map(c=>`<option value="${esc(c.id)}">${c.busy?'•••  ':''}${esc(c.name||unnamed())}</option>`).join(''))
 picker.value=id
 const atEnd=box.scrollHeight-box.scrollTop-box.clientHeight<60
 const parts=chats.turns.map((turn,i)=>{
  const reply=turn.answer?esc(turn.answer):turn.error?`<span class="chatError">${esc(turn.error)}</span>${btn(t('Вернуть в поле ввода','Edit message'),'retryChat',i,'soft')}`:
    busy&&i===chats.turns.length-1?`<span class="typing">${t('Аяна печатает…','Ayana is typing…')}</span>`:esc(t('Ответ прерван','Reply interrupted'))
  return `<div class="myText" dir="auto">${esc(turn.question)}</div><div class="ayText">${avatar(turn.answer?0:3,30)}<div dir="auto">${reply}</div></div>`
 })
 update(box,parts.length?parts.join(''):welcome())
 if(reset){
  $('#chatTitle').hidden=true
  input.value=drafts.get(id)?.text||''
  $('#mode').value=drafts.get(id)?.mode||'chat'
  if($('#chatConfig').hidden)input.focus()
 }
 $('#controlHint').hidden=$('#mode').value!=='control'
 if(reset||atEnd||busy)box.scrollTop=box.scrollHeight
 $('#ask').disabled=!chat
 $('#ask').textContent=busy?t('Остановить','Stop'):t('Отправить','Send')
 provider()
}
function receiveChats(msg){
 const reset=chats.active!==msg.active
 chats=msg
 if(msg.active===pendingChat||reset)pendingChat=''
 for(const id of drafts.keys())if(!msg.items.some(c=>c.id===id))drafts.delete(id)
 syncChat(reset)
}
function rememberDraft(){
 if(chats.active)drafts.set(chats.active,{text:$('#question').value,mode:$('#mode').value})
}
function chatPrefix(kind){
 return {control:'',summary:t('Кратко перескажи страницу.','Summarize the page.'),compare:t('Сравни две страницы.','Compare both pages.'),chat:''}[kind]
}
function sendChat(){
 const id=chats.active
 if(!id||pendingChat===id)return
 if(currentChat()?.busy){post('chatStop',id);return}
 const input=$('#question'),kind=$('#mode').value
 if(kind==='translate'){show();post('translate');return}
 if((kind==='summary'||kind==='compare')&&(!A.url||A.error||kind==='compare'&&!S.split)){
  toast(kind==='compare'?t('Сначала разделите экран','Split screen first'):t('Откройте страницу','Open a page'));return
 }
 const prefix=chatPrefix(kind)
 const prompt=(prefix+' '+input.value.trim()).trim()
 if(prompt.length>8000){toast(t('Сократите сообщение до 8 000 символов','Shorten the message to 8,000 characters'));return}
 if(!prompt){input.focus();return}
 pendingChat=id
 drafts.delete(id);input.value='';$('#mode').value=kind==='control'?'control':'chat'
 post('ai',prompt,kind,{thread:id})
 input.focus()
}
function chatCommand(cmd,v){
 const id=chats.active, input=$('#question'),rename=$('#chatTitle'),field=$('#chatTitle input')
 switch(cmd){
 case 'chatNew':post(cmd);break
 case 'chatDelete':post(cmd,id);break
 case 'renameChat':rename.hidden=false;field.value=currentChat()?.name||'';field.focus();field.select();break
 case 'cancelChatName':rename.hidden=true;break
 case 'saveChatName':if(field.value.trim()){post('chatRename',id,field.value.trim());rename.hidden=true}break
 case 'chatSettings':
  $('#chatConfig').hidden=!$('#chatConfig').hidden
  $('#conversation').hidden=!$('#chatConfig').hidden
  if($('#chatConfig').hidden){provider();input.focus()}
  break
 case 'suggestChat':case 'retryChat':
  if(cmd==='retryChat'){
   const turn=chats.turns[Number(v)]
   const prefix=chatPrefix(turn.mode)
   input.value=turn.question.startsWith(prefix)?turn.question.slice(prefix.length).trim():turn.question
   $('#mode').value=turn.mode
  }else input.value=v
  rememberDraft();input.focus();break
 }
}
document.addEventListener('change',e=>{
 if(e.target.id==='chatPicker')post('chatSwitch',e.target.value)
 if(e.target.id==='mode'){$('#controlHint').hidden=e.target.value!=='control';rememberDraft()}
})
document.addEventListener('input',e=>{if(e.target.id==='question')rememberDraft()})
document.addEventListener('keydown',e=>{
 if(e.isComposing||e.key!=='Enter'||e.shiftKey)return
 if(e.target.id==='question'){
  e.preventDefault()
  if(!currentChat()?.busy&&!e.repeat)sendChat()
 }else if(e.target.closest('#chatTitle')){e.preventDefault();chatCommand('saveChatName')}
})
