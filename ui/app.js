'use strict'
const $=s=>document.querySelector(s), post=(cmd,v='',k='',extra={})=>chrome.webview.postMessage({cmd,v,k,...extra})
window.onerror=(msg,url,line)=>{post('fault',msg+' #'+line);console.error(msg,line)}
let S={}, D={prefs:{},quick:[],marks:[],todos:[],closed:[],history:[]}, A={},panel='',target='',dialog={},now=new Date(),face=0,toastTimer,clip='',lastLayout='',lastActive='',quote=0
const g=(k,d='')=>D.prefs[k]??d, on=(k,d=false)=>g(k,d?'1':'0')==='1'
const t=(ru,en)=>g('lang')==='en'?en:ru
const esc=s=>String(s??'').replace(/[<>&"']/g,x=>({'<':'&lt;','>':'&gt;','&':'&amp;','"':'&quot;',"'":'&#39;'}[x]))
const ico=(name,cl='')=>name==='shorts'?shortsIcon():name==='spotify'||name==='telegram'?logo({url:'https://'+name+'.com',title:name}):`<svg class="${cl}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${paths[name]||paths.circle}</svg>`
const attrs=(cmd,v='')=>`data-cmd="${cmd}" data-v="${esc(v)}"`
const b=(name,cmd,label,v='',cl='',off=false)=>`<button class="ico ${cl}" ${attrs(cmd,v)} title="${esc(label)}" aria-label="${esc(label)}" ${off?'disabled':''}>${ico(name)}</button>`
const btn=(text,cmd,v='',cl='primary')=>`<button class="${cl}" ${attrs(cmd,v)}>${esc(text)}</button>`
const row=(icon,title,cmd,v='',hint='')=>`<button class="row" ${attrs(cmd,v)}>${ico(icon)}<span class="grow cut">${esc(title)}</span><small>${esc(hint)}</small></button>`
const head=(ic,title,end='')=>`<div class="head">${ico(ic)}<span class="grow">${title}</span>${end}</div>`
const empty=()=>`<p>${t('Здесь пока пусто','Nothing here yet')}</p>`
const avatar=(mood=0,size=38)=>on('mascot',true)?`<i class="avatar" style="--face:${[42.45,56.5,70.45,84.5,98.4][mood]||42.45}%;--size:${size}px"></i>`:''
let sideComments=false
function layout(){
 const r=$('#stage').getBoundingClientRect()
 const drawer=$('#drawer'),floating=!!panel
 if(floating){
  // Leave room for both margins, the drawer border and the one control below the video.
  const room=r.height-12-($('#drawer.shortsPane .shortsControls')?.offsetHeight||0)
  const limit=panel==='shortsSide'?Math.min(r.width-12-Math.min(270,r.width*.35),Math.floor(room*9/16)):Math.max(150,r.width-12)
  drawer.style.maxWidth=Math.max(2,limit)+'px'
  if(panel==='shortsSide'){
   const width=drawer.clientWidth-parseFloat(getComputedStyle(drawer).paddingRight)
   const extra=sideComments?Math.max(0,Math.min(380,Math.floor(r.width-width-12))):0
   drawer.style.setProperty('--comments',extra+'px')
   drawer.classList.toggle('discuss',!!extra)
  }
  const anchor=[...document.querySelectorAll('.extBtn')].find(x=>x.dataset.v===extId)
  const bubble=drawer.classList.contains('extBubble')
  const edge=bubble&&anchor?.offsetWidth?anchor.getBoundingClientRect().right+2:r.right
  const left=drawer.classList.contains('leftDrawer')?r.left:Math.max(r.left,Math.min(r.right,edge)-drawer.offsetWidth-(bubble?0:10))
  drawer.style.left=Math.round(left-$('#workspace').getBoundingClientRect().left)+'px'
 }else{drawer.style.left='';drawer.style.maxWidth=''}
 const overlay=floating?drawer.getBoundingClientRect():null
 // Native WebViews need the final cutout, independent of the entrance animation.
 if(overlay&&drawer.matches('.settingsDrawer,.menuDrawer'))overlay.x=$('#workspace').getBoundingClientRect().left+drawer.offsetLeft
 const box=panel==='extensionView'?$('#body').getBoundingClientRect():null
 const music=panel==='spotify'&&musicOpen?$('#musicSpace')?.getBoundingClientRect():null
 const side=panel==='telegramSide'?$('#body').getBoundingClientRect():panel==='shortsSide'?$('#shortsSpace')?.getBoundingClientRect():null
 if(side&&panel==='shortsSide')side.width+=parseFloat(getComputedStyle(drawer).paddingRight)
 const coords={shortsSide:panel==='shortsSide',dx:overlay?.x||0,dy:overlay?.y||0,dw:overlay?.width||0,dh:overlay?.height||0,sx:side?.x||0,sy:side?.y||0,sw:side?.width||0,sh:side?.height||0,mx:music?.x||0,my:music?.y||0,mw:music?.width||0,mh:music?.height||0,x:r.x,y:r.y,w:r.width,h:r.height,ex:box?.x||0,ey:box?.y||0,ew:box?.width||0,eh:box?.height||0}
 const key=JSON.stringify(coords)+devicePixelRatio
 if(key!==lastLayout){lastLayout=key;post('layout','','',coords)}
}
const layoutWatcher=new ResizeObserver(layout)
for(const element of ['#stage','#drawer','#body'])layoutWatcher.observe($(element))
window.onresize=layout
function update(el,html){
 const e=typeof el==='string'?$(el):el
 if(e._html!==html){
  if(e.id==='menuScene')gifPlayback.release(e)
  e.innerHTML=html;e._html=html
 }
}
function title(x){return x.title||x.url||t('Новая вкладка','New tab')}
function fav(x){return `<span class="fav">${x.busy?ico('loader-circle','spin'):x.icon?`<img src="${esc(x.icon)}">`:ico(x.pin?'pin':x.url?'globe':'sparkles')}</span>`}
function tab(x){
 const group=x.group?`<i class="groupdot" style="background:hsl(${Array.from(x.group).reduce((a,c)=>a+c.charCodeAt(0)*7,0)%360} 85% 72%)"></i>`:''
 return `<div class="tab ${[S.active,S.split].includes(x.id)?'active':''} ${x.asleep?'asleep':''}" draggable="false" data-id="${x.id}" ${attrs('select',x.id)} ${on('tabPreview',true)?'aria-label':'title'}="${esc((x.group?x.group+' · ':'')+title(x))}">${group}${fav(x)}<span class="cut grow">${esc(title(x))}</span>${S.mini===x.id?b('picture-in-picture-2','returnVideo',t('Вернуть видео во вкладку','Return video to tab'),x.id,'pink'):''}${x.pin?ico('pin'):''}${x.playing||x.muted?b(x.muted?'volume-x':'volume-2','mute',t('Звук','Sound'),x.id):''}${b('x','close',t('Закрыть','Close'),x.id)}</div>`
}
const labels=()=>({
 picture:['image',t('Изображение из буфера','Clipboard image')],
 menuEdit:['pencil',t('Редактор меню','Edit menu')],quickEdit:['pencil',t('Изменить плитку','Edit shortcut')],telegramSide:['telegram','Telegram Web'],shortsSide:['shorts','YouTube Shorts'],spotify:['spotify','Spotify Web'],controls:['sliders-horizontal',t('Настроить браузер','Customize browser')],menu:['settings',t('Меню','Menu')],tabs:['panels-top-left',t('Вкладки','Tabs')],tab:['panel-top',t('Вкладка','Tab')],spaces:['layers',t('Пространства','Workspaces')],marks:['bookmark',t('Закладки','Bookmarks')],history:['rotate-ccw-clock',t('История','History')],downloads:['download',t('Загрузки','Downloads')],extensions:['puzzle',t('Расширения','Extensions')],settings:['settings-2',t('Настройки','Settings')],appearance:['palette',t('Оформление','Appearance')],profiles:['users',t('Профили','Profiles')],aya:['sparkles',t('Аяна','Ayana')],notes:['notebook-pen',t('Заметки','Notes')],tasks:['activity',t('Диспетчер задач','Task manager')],permissions:['shield-check',t('Разрешения сайтов','Site permissions')],sources:['import',t('Импорт и экспорт','Import and export')],palette:['command',t('Команды','Commands')],privacy:['shield',t('Конфиденциальность','Privacy')],split:['columns-2',t('Разделить экран','Split screen')],qr:['qr-code',t('QR-код','QR code')],reader:['book-open',t('Чтение','Reader')],quick:['layout-grid',t('Быстрый доступ','Quick access')],keys:['keyboard',t('Горячие клавиши','Shortcuts')],password:['key-round',t('Пароли','Passwords')],tools:['wrench',t('Инструменты','Tools')],calendar:['calendar-days',t('Календарь','Calendar')],closed:['rotate-ccw',t('Недавно закрытые','Recently closed')]
})
const pb=(p,cl='')=>b(labels()[p][0],'panel',labels()[p][1],p,cl+(p===panel?' sel':''))
paths['arrow-up']='<path d="M12 20V4m-7 7 7-7 7 7"/>'
paths['arrow-down']='<path d="M12 4v16m-7-7 7 7 7-7"/>'
paths.languages='<path d="M2 5h12M8 2v3M4 9l7 7M12 5c-1 6-5 10-10 13M12 22l5-13 5 13M14 18h6"/>'
const translateTitle=()=>S.translating?t('Остановить','Stop'):S.translated?t('Показать оригинал','Show original'):S.hasTranslation?t('Показать перевод','Show translation'):t('Перевести страницу','Translate page')
const translateTarget=()=>select('translator',t('Способ перевода','Translation service'),[['ai',t('Модель Аяны','Ayana model')],['cloud',t('Машинный · Google Cloud','Machine · Google Cloud')]],'ai')+
 p(t('Длинные страницы Аяна переводит по частям. Нажмите Alt+T, чтобы переключаться между переводом и оригиналом.','Ayana splits long pages into parts. Press Alt+T to switch between the translation and the original.'))+
 pref('translateKey','Google Cloud Translation · API key','','password')+p(t('Машинный перевод отправляет текст в Google Cloud. Нужен ваш ключ, возможна плата за использование API.','Machine translation sends text to Google Cloud. Your own API key is required and usage may be billed.'))+select('target',t('Язык перевода','Translate to'),[['ru','Русский'],['en','English'],['de','Deutsch'],['es','Español'],['fr','Français'],['ja','日本語'],['zh','中文']],t('ru','en'))
const storeAction=()=>S.installing?(S.storeAdding?ico('loader-circle','spin'):btn(t('Отменить','Cancel'),'cancelSponsor','','soft')):btn(t('Установить в Ayana','Install in Ayana'),'storeInstall',S.store)
const storeNotice=()=>S.store===S.storeTarget&&S.storeStatus?S.storeStatus:t('Chrome Web Store · Расширения Manifest V3','Chrome Web Store · Manifest V3 extensions')
const storeBox=()=>S.store?`<div class="sponsorBox"><strong>Chrome Web Store</strong>${p(storeNotice())}${storeAction()}</div>`:''
const releaseBox=()=>`<div class="line"><strong class="grow">AyanaBrowser ${esc(S.version||'0.10.10')}</strong>${S.checking?(S.updatePercent>=0?btn(t('Отмена','Cancel'),'cancelUpdate','','soft'):ico('loader-circle','spin')):btn(t('Обновить','Update'),'updates')}</div>
 ${S.updatePercent>=0?`<progress value="${S.updatePercent}" max="100"></progress>`:''}
 <small aria-live="polite">${esc(S.updateStatus||t('При наличии новой версии браузер перезапустится','Restarts if a new version is available'))}${S.updatePercent>=0?' · '+S.updatePercent+'%':''}</small>`
function translationSwitch(){
 const version=(value,title,checked)=>`<button type="button" ${attrs('translate',value)} aria-pressed="${checked}" title="${title} · Alt+T">${title}</button>`
 return ico('languages')+`<div class="translationSwitch" role="group" aria-label="${t('Версия страницы','Page version')}">
  ${version('original',t('Оригинал','Original'),!S.translated)}
  ${version('translated',t('Перевод','Translation'),S.translated)}
 </div>`+b('rotate-cw','translate',t('Перевести страницу заново','Translate page again'),'refresh')+
 b('x','hideTranslation',t('Скрыть панель · Alt+T для переключения','Hide bar · Alt+T to switch'))
}
function notice(){
 let value=''
 const msg=str=>`<span class="message">${esc(str)}</span>`
 if(S.translating)value=ico('languages')+msg(S.translationInfo)+btn(translateTitle(),'translate','stop','soft')
 else if(S.hasTranslation&&!S.hideTranslation)value=translationSwitch()
 else if(S.googleBlocked)value=ico('triangle-alert')+msg(t('Google проверяет трафик. Пройдите проверку на странице. Если IP меняется, проверьте VPN или прокси.','Google is checking traffic. Complete the challenge below. If your IP changes, check your VPN or proxy.'))+btn(t('Прокси Windows','Windows proxy'),'proxySettings','','soft')+btn(t('Справка Google','Google Help'),'googleHelp','','soft')+btn(t('Искать в DuckDuckGo','Search DuckDuckGo'),'altSearch')
 else if(S.store&&!S.guest)value=ico('puzzle')+msg(storeNotice())+storeAction()+pb('extensions')
 else if(!A.url&&S.guest)value=ico('venetian-mask')+msg(t('Инкогнито · История и cookies удаляются при закрытии всех окон этого сеанса. Скачанные файлы останутся на ПК.','Incognito · History and cookies are discarded when all session windows close. Downloads stay on your PC.'))
 else if(!A.url&&S.newer)value=ico('download')+msg(S.updateStatus)+btn(t('Меню','Menu'),'panel','menu','soft')
 else if(S.offerDefault)value=ico('globe')+msg(t('Сделать AyanaBrowser браузером по умолчанию?','Make AyanaBrowser your default browser?'))+btn(t('Выбрать в Windows','Choose in Windows'),'chooseDefault')+btn(t('Позже','Later'),'later','','soft')+b('x','noDefault',t('Больше не предлагать','Don’t ask again'))
 update('#notice',value)
 $('#notice').hidden=!value
 if($('#releaseCard'))update('#releaseCard',releaseBox())
 if($('#storeCard'))update('#storeCard',storeBox())
}
function tile(x,speed){
 const img=D.quickArt?.[x.url]
 if(!img&&speed){
  let domain=''
  try{domain=new URL(x.url).hostname.replace(/^www\./,'')}catch{}
  const hue=Array.from(domain).reduce((a,c)=>(a*31+c.codePointAt(0))%360,180)
  return `<button draggable="true" class="link picture domain" style="--h:${hue}" ${attrs('go',x.url)} title="${esc(x.title+' · '+x.url)}"><strong class="cut">${esc(domain||x.title)}</strong></button>`
 }
 return img&&/^image\/[a-f0-9]{32}$/.test(img)?`<button draggable="true" class="link picture" ${attrs('go',x.url)} title="${esc(x.title+' · '+x.url)}"><img alt="${esc(x.title)}" loading="lazy" decoding="async" src="${esc(img)}"></button>`:`<button draggable="true" class="link" ${attrs('go',x.url)} title="${esc(x.url)}">${logo(x)}<span class="cut">${esc(x.title)}</span></button>`
}
let exportsInfo=null, fileStatus='', wizardBusy=false, awaitingOpera=false, sourceIndex='0', migrationText=''
function importFiles(){
 if(S.guest)return ''
 return row('import',t('Перенести из браузера','Import from browser'),'panel','sources')+
  row('key-round',t('Мои аккаунты','My accounts'),'vault')
}
function choices(){
 const data=exportsInfo
 if(!data)return `<div class="wizardLoad">${ico('loader-circle','spin')}${t('Проверяю профиль…','Checking profile…')}</div>`
 const info=data.available, known=t('Доступно','Available'),none=t('В профиле нет данных','Not available')
 const choose=(key,icon,title,sub,enabled,checked=false,pick='')=>`<div class="pickRow ${enabled?'':'emptyRow'}">
   <label for="${key}">${ico(icon)}<span class="grow"><b>${title}</b><small>${esc(sub)}</small></span><input id="${key}" type="checkbox" ${enabled?'':'disabled'} ${enabled&&checked?'checked':''}></label>${pick}</div>`
 const marks=info.bookmarks==null?known:t('Ссылок · ','Links · ')+info.bookmarks+(info.tiles?t('   /   Плиток · ','   /   Tiles · ')+info.tiles:'')
 let out=choose('iMarks','bookmark',t('Закладки и экспресс-панель','Bookmarks and Speed Dial'),info.marks?marks:none,info.marks,true)
 out+=choose('iHistory','rotate-ccw-clock',t('История','History'),info.history?t('До 5 000 адресов','Up to 5,000 addresses'):none,info.history)
 out+=choose('iPrefs','settings-2',t('Настройки','Settings'),info.prefs?t('Поиск, запуск и перевод','Search, startup and translation'):none,info.prefs)
 if(S.guest)return out
 for(const login of [true,false]){
  const list=data.items.filter(x=>x.passwords===login)
  const opera=data.opera&&login
  const key=login?'iAccounts':'iSessions'
  const title=login?t('Пароли и аккаунты','Passwords and accounts'):t('Сеансы сайтов · cookies','Site sessions · cookies')
  const sub=list.length?t('Экспортов найдено · ','Exports found · ')+list.length:opera?t('Откроется экспорт в Opera GX','Opens password export in Opera GX'):
   login?t('Нет доступного экспорта CSV','No CSV export available'):t('Нужен экспорт JSON. Входы из Opera напрямую не переносятся.','Requires a JSON export. Opera sessions cannot be copied directly.')
  const select=list.length?`<select id="${key}File" class="field exportChoice" aria-label="${title}">
   ${list.length>1?`<option value="">${t('Выберите один из найденных экспортов','Choose one of the detected exports')}</option>`:''}
   ${list.map(x=>`<option value="${esc(x.id)}">${esc(x.label+' · '+x.date)}</option>`).join('')}
   ${opera?`<option value="opera">${t('Получить свежий экспорт из Opera GX','Request a fresh Opera GX export')}</option>`:''}
   </select>`:''
  out+=choose(key,login?'key-round':'globe',title,sub,list.length>0||opera,false,select)
 }
 out+=`<div class="line">${btn(t('Выбрать папку с экспортами','Select export folder'),'exportFolder',sourceIndex,'soft')}</div>`
 if(data.chosen)out+=p(t('Все CSV и JSON в папке «','All CSV and JSON files in “')+data.chosen+t('». Проверьте выбор перед переносом.','”. Check your selection before importing.'))
 return out
}
function wizard(items){
 const waiting=dialog.sources===undefined
 const source=items.length?`<label class="sourceLabel" for="source">${t('Браузер и профиль','Browser and profile')}</label>
  <select id="source" class="field">${items.map((label,i)=>`<option value="${i}" ${String(i)===sourceIndex?'selected':''}>${esc(label)}</option>`).join('')}</select>`:''
 return `<section class="wizard">
 <div class="line wizardLead">${avatar(0,40)}<span class="grow"><b>${t('Перенос данных','Import browser data')}</b><small>${waiting?t('Ищу браузеры…','Finding browsers…'):t('Профилей найдено · ','Profiles found · ')+items.length}</small></span>${b('rotate-cw','rescan',t('Найти браузеры заново','Scan for browsers again'))}</div>
 ${source}${items.length?`<div id="exports">${choices()}</div>
 <button class="primary" data-cmd="migrate" disabled>${t('Перенести','Import')}</button>
 <progress id="progress" max="100" value="0" hidden></progress><p id="migrationResult" role="status">${esc(migrationText)}</p>`:waiting?'':p(t('Подходящие профили не найдены.','No compatible profiles found.'))}
 <div id="handoff" role="status" hidden></div>
 <p id="fileResult" role="status">${esc(fileStatus)}</p>
 ${S.guest?'':row('key-round',t('Мои аккаунты','My accounts'),'vault')}
 <details ${items.length?'':'open'}><summary>${t('Импорт из файла и экспорт','Import from file and export')}</summary>
 ${S.guest?'':`<div class="line fileButtons">${btn(t('Пароли · CSV','Passwords · CSV'),'importPasswords','','soft')}${btn('Cookies · JSON','importCookies','','soft')}</div>`}
 ${h(t('Закладки HTML','HTML bookmarks'))}${btn(t('Импорт','Import'),'html','','soft')} ${btn(t('Экспорт','Export'),'export','','soft')}</details>
 </section>`
}
function selection(){
 const checked=id=>!!$('#'+id)?.checked
 const file=(id,fallback)=>checked(id)?($('#'+id+'File')?.value??fallback):''
 return {marks:checked('iMarks'),history:checked('iHistory'),prefs:checked('iPrefs'),logins:file('iAccounts',exportsInfo?.opera?'opera':''),sessions:file('iSessions','')}
}
function enableWizard(){
 const root=$('.wizard')
 if(!root)return
 const locked=wizardBusy||awaitingOpera
 root.querySelectorAll('button:not([data-cmd=migrate],[data-cmd=cancelHandoff]),select').forEach(x=>x.disabled=locked)
 root.querySelectorAll('.pickRow:not(.emptyRow) input').forEach(x=>x.disabled=locked)
 const go=root.querySelector('[data-cmd=migrate]')
 if(!go)return
 const config=selection(),count=Object.values(config).filter(Boolean).length
 go.disabled=locked||!count||($('#iAccounts')?.checked&&!config.logins)||($('#iSessions')?.checked&&!config.sessions)
 go.textContent=awaitingOpera?t('Ожидаю Opera GX…','Waiting for Opera GX…'):wizardBusy?t('Переношу…','Importing…'):
  config.logins==='opera'&&count===1?t('Получить пароли из Opera GX','Get passwords from Opera GX'):t('Перенести','Import')+(count?'  ·  '+count:'')
}
function scanExports(quiet=false){
 if(panel!=='sources'||!$('#source')||wizardBusy||awaitingOpera)return
 sourceIndex=$('#source').value
 if(!quiet){exportsInfo=null;$('#exports').innerHTML=choices();enableWizard()}
 post('findExports',sourceIndex)
}
function renderChoices(msg){
 if(panel!=='sources'||msg.source!==sourceIndex||!$('#exports'))return
 if(JSON.stringify(exportsInfo)===JSON.stringify(msg))return
 const previous=exportsInfo&&selection()
 exportsInfo=msg;S.hasVault=msg.hasVault
 $('#exports').innerHTML=choices()
 if(previous){
  for(const [id,value] of Object.entries({iMarks:previous.marks,iHistory:previous.history,iPrefs:previous.prefs,iAccounts:previous.logins,iSessions:previous.sessions})){
   const box=$('#'+id), select=$('#'+id+'File')
   if(!box||box.disabled)continue
   if(value&&select&&[...select.options].some(o=>o.value===value))select.value=value
   box.checked=!!value&&(!select||select.value===value)
  }
 }
 enableWizard();chromeUI()
}
window.addEventListener('focus',()=>scanExports(true))
paths.railClose='<rect x="3" y="4" width="18" height="16" rx="3"/><path d="M9 4v16m7-11-3 3 3 3"/>'
paths.railOpen='<rect x="3" y="4" width="18" height="16" rx="3"/><path d="M9 4v16m4-11 3 3-3 3"/>'
const railTitle=()=>on('rail',true)?t('Свернуть боковую панель','Collapse sidebar'):t('Развернуть боковую панель','Expand sidebar')
function railButton(){
 const expanded=on('rail',true)
 return b(expanded?'railClose':'railOpen','toggleRail',railTitle()+' · Alt+B','','railButton'+(expanded?'':' pink')).replace('<button ','<button aria-controls="rail" aria-expanded="'+expanded+'" ')
}
const miniTitle=()=>S.mini===A.id?t('Вернуть видео во вкладку','Return video to tab'):t('Мини-плеер','Pop out video')
function shieldButton(){
 if(!on('shieldBtn',true))return ''
 const label=t('Блокировка рекламы','Ad blocking')+' · '+(S.shieldOn?t('Заблокировано','Blocked')+' '+S.adCount:t('Выключена','Off'))
 return `<button class="ico shieldBtn ${S.shieldOn?'pink':''} ${panel==='privacy'?'sel':''}" ${attrs('panel','privacy')} title="${label}" aria-label="${label}">${ico(S.shieldOn?'shield-check':'shield-off')}${S.shieldOn&&S.adCount?`<span>${S.adCount>99?'99+':S.adCount}</span>`:''}</button>`
}
function shieldBox(){
 const local=S.siteHost&&on('shield',true)
 const site=local?`<div class="card shieldCard"><div class="line">${ico(S.shieldOn?'shield-check':'shield-off',S.shieldOn?'pink':'')}<b class="cut grow" title="${esc(S.siteHost)}">${esc(S.siteHost)}</b></div>
 <div class="line"><strong id="pageBlocked">${S.adCount}</strong>${t('заблокировано на странице','blocked on this page')}</div>
 ${btn(S.shieldOn?t('Разрешить рекламу на сайте','Allow ads on this site'):t('Снова блокировать на сайте','Resume blocking here'),'siteShield',S.siteHost,'soft')}
 ${row('rotate-cw',t('Обновить страницу','Reload page'),'reloadSite')}</div>`:''
 return toggle('shield',t('Блокировать рекламу и трекеры','Block ads and trackers'),true)+site+
 (on('shield',true)?toggle('hideAds',t('Скрывать рекламные блоки','Hide ad slots'),true):'')+
 `<p>${t('Всего заблокировано запросов','Total requests blocked')} · <b id="totalBlocked">${S.blocked}</b></p>`+
 h(t('Данные браузера','Browsing data'))
}
let extReady=false
let extId='',extMode='',extFocus=''
const extIcon=o=>o.icon?`<img class="extIcon" src="${esc(o.icon)}" alt="">`:ico('puzzle')
const extPin=o=>b('pin','pinExt',o.pin?t('Открепить','Unpin'):t('Закрепить на панели','Pin to toolbar'),o.id,o.pin?'pink':'')
const extOptions=o=>o.isEnabled&&o.hasOptions?b('settings-2','openOptions',t('Настройки расширения','Extension settings'),o.id):''
function extButtons(){
 if(S.guest||!on('extensionsBtn',true))return ''
 return (dialog.extensions||[]).filter(o=>o.isEnabled&&o.pin).slice(0,6).map((o,i)=>
 `<button class="ico extBtn ext${i} ${panel==='extensionView'&&extId===o.id?'sel':''}" ${attrs('openExt',o.id)} title="${esc(o.name)}" aria-label="${esc(o.name)}">${extIcon(o)}</button>`).join('')
}
function extCards(items){
 if(!items.length)return ''
 return h(t('Установленные','Installed'))+items.map(o=>{
  const fallback=!o.hasPanel&&!o.hasOptions&&o.isEnabled
  return `<div class="card extCard ${extFocus===o.id?'selected':''}" id="ext-${o.id}">
  <div class="line">${extIcon(o)}<b class="grow" title="${esc(o.name)}">${esc(o.name)}</b>${extPin(o)}</div>
  ${fallback?p(t('У расширения нет доступной панели или страницы настроек.','No panel or settings page is available.')):''}
  <div class="line extActions">${o.isEnabled&&o.hasPanel?btn(t('Открыть','Open'),'openExt',o.id,'soft'):''}
  ${btn(o.isEnabled?t('Выключить','Disable'):t('Включить','Enable'),'toggleExt',o.id,'soft')}
  <span class="grow"></span>${extOptions(o)}${b('trash','delExt',t('Удалить','Remove'),o.id)}</div></div>`
 }).join('')+h(t('Добавить расширение','Add an extension'))
}
function extHeader(){
 const o=dialog.extensions?.find(item=>item.id===extId)
 if(!o)return
 const name=o.sitePanel&&extMode!=='options'&&S.siteHost?o.name+' · '+S.siteHost:o.name
 $('#panelHead').innerHTML=b('arrow-left','manageExt',t('Все расширения','All extensions'),o.id)+extIcon(o)+
 `<span class="grow cut" title="${esc(name)}">${esc(name)}</span>`+extPin(o)+
 (extMode==='options'?(o.hasPanel?b('puzzle','openExt',t('Панель расширения','Extension panel'),o.id):''):extOptions(o))+
 b('x','dismiss',t('Закрыть','Close'))
 if(!extReady)$('#body').innerHTML='<p>'+t('Открываю расширение…','Opening extension…')+'</p>'
}
function manageExtension(id){
 show('extensions');extFocus=id;drawPanel()
 $('#ext-'+id)?.scrollIntoView({block:'nearest'})
}
function openExtension(id,options){
 const o=dialog.extensions?.find(item=>item.id===id)
 if(!o?.isEnabled||(!o.hasPanel&&!o.hasOptions)){manageExtension(id);return}
 const mode=options||!o.hasPanel?'options':'popup'
 if(panel==='extensionView'&&extId===id&&extMode===mode){show();return}
 extId=id;extMode=mode;extReady=false
 const drawer=$('#drawer')
 drawer.style.removeProperty('--popup-w');drawer.style.removeProperty('--popup-h')
 show('extensionView')
 post('extView',id,mode)
}
let previewTimer,previewAnchor,previewShown=false
function endPreview(){
 clearTimeout(previewTimer)
 previewAnchor=null
 if(previewShown){previewShown=false;post('previewOff')}
}
function hoverTab(el){
 if(el===previewAnchor)return
 endPreview()
 if(!el||!on('tabPreview',true))return
 previewAnchor=el
 previewTimer=setTimeout(()=>{
  if(!el.isConnected||el!==previewAnchor||document.hidden)return
  const r=el.getBoundingClientRect()
  if(!r.width||!r.height)return
  previewShown=true
  post('preview',el.dataset.id,el.closest('#vertical')?'vertical':'horizontal',{x:r.x,y:r.y,w:r.width,h:r.height})
 },360)
}
document.addEventListener('pointerover',e=>{if(!e.buttons&&e.pointerType!=='touch')hoverTab(e.target.closest('.tab'))})
document.addEventListener('pointerout',e=>{if(previewAnchor&&!previewAnchor.contains(e.relatedTarget))endPreview()})
for(const event of ['pointerdown','dragstart','keydown','wheel','contextmenu','visibilitychange'])document.addEventListener(event,endPreview,true)
window.addEventListener('blur',endPreview)
window.addEventListener('resize',endPreview)
function renderTabs(vertical){
 $('#vertical').style.width=g('width.vertical')?g('width.vertical')+'px':''
 const list=S.tabs.filter(x=>x.space===S.space).sort((a,b)=>+b.pin-+a.pin)
 const target=vertical?$('#vertical'):$('#horizontal')
 const other=vertical?$('#horizontal'):$('#vertical')
 if(other._tabNodes){other._tabNodes=null;other._html=null}
 update(other,vertical?`<button data-panel="spaces" class="soft">${ico('layers')}${esc(S.space)}</button>`:'')
 const add=b('plus','new',t('Новая вкладка','New tab')+' · Ctrl+T')
 if(!target._tabNodes||target._add!==add){
  target._html=null;target._add=add
  target.innerHTML=add
  target._tabNodes=new Map()
 }
 const nodes=target._tabNodes
 const alive=new Set(list.map(o=>o.id))
 const animate=target._space===S.space&&motionOK()&&on('tabMotion',true)
 target._space=S.space
 const changed=animate&&(nodes.size!==alive.size||list.some(x=>!nodes.has(x.id)))
 const positions=new Map()
 if(changed)for(const [id,item] of nodes)positions.set(id,item.el.getBoundingClientRect())
 for(const [id,item] of nodes)if(!alive.has(id)){
  if(animate)leaveTab(item.el,positions.get(id),vertical)
  item.el.remove();nodes.delete(id)
 }
 const language=g('lang'),preview=on('tabPreview',true)
 let cursor=target.firstElementChild
 for(const x of list){
  let item=nodes.get(x.id)
  const prev=item?.data,active=x.id===S.active||x.id===S.split,mini=x.id===S.mini
  // A state message for one title or spinner should not rebuild every tab's SVG markup.
  if(!prev||prev.title!==x.title||prev.url!==x.url||prev.group!==x.group||
    prev.busy!==x.busy||prev.pin!==x.pin||prev.icon!==x.icon||prev.asleep!==x.asleep||
    prev.muted!==x.muted||prev.playing!==x.playing||item.active!==active||
    item.mini!==mini||item.language!==language||item.preview!==preview){
   const html=tab(x)
   const el=document.createElement('template')
   el.innerHTML=html
   const next=el.content.firstElementChild
   if(item){if(item.el===cursor)cursor=next;item.el.replaceWith(next)}
   item={data:x,active,mini,language,preview,el:next}
   nodes.set(x.id,item)
  }
  if(item.el!==cursor)target.insertBefore(item.el,cursor)
  cursor=item.el.nextElementSibling
 }
 if(changed)for(const [id,{el}] of nodes){
  const before=positions.get(id)
  if(!before){
   el.animate([{opacity:0,transform:vertical?'translateX(-22px) scale(.93)':'translateY(12px) scale(.86)'},{opacity:1,transform:'none'}],{duration:225,easing:'cubic-bezier(.15,.83,.3,1)'})
  }else{
   const after=el.getBoundingClientRect(),dx=before.x-after.x,dy=before.y-after.y
   if(dx||dy)el.animate([{transform:'translate('+dx+'px,'+dy+'px)'},{transform:'none'}],{duration:180,easing:'ease-out'})
  }
 }
 if(previewAnchor&&!previewAnchor.isConnected)endPreview()
}
function chromeUI(){
 notice()
 const vertical=on('vertical')
 const second=S.tabs.find(o=>o.id===S.split)
 splitStyle(S.splitRatio)
 $('#splitbar').hidden=!second||!on('splitBar',true)
 if(second) update('#splitbar',`<span class="cut" title="${esc(A.url)}">${esc(A.url)}</span>${b('arrow-left-right','swap',t('Обменять','Swap'))}<span class="cut" title="${esc(second.url)}">${esc(second.url)}</span>${b('minus','splitBar',t('Скрыть строку адресов','Hide address strip'))}${b('x','unsplit',t('Закрыть разделение','Stop split'))}`)
 renderTabs(vertical)
 update('#brand',`<button data-panel="spaces" title="${esc(S.space)}"><span aria-hidden="true" class="brandMark"></span></button>`)
 update('#win',pb('tabs')+b('minus','min',t('Свернуть','Minimize'))+b(S.max?'copy':'square','max',t('Размер окна','Window size'))+b('x','exit',t('Закрыть окно','Close window')))
 update('#nav',(on('right')?'':railButton())+b('arrow-left','back',t('Назад','Back'),'','',!S.back)+b('arrow-right','forward',t('Вперёд','Forward'),'','',!S.forward)+b(A.busy?'x':'rotate-cw',A.busy?'stop':'reload',t('Обновить / Остановить','Reload / Stop'),'','',!A.url)+(on('homeBtn',true)?b('house','home',t('На главную','Home'),'','optional'):''))
 update('#secure',b(!A.url?'search':!A.error&&A.url.startsWith('https://')?'lock-keyhole':'triangle-alert','panel',t('Данные сайтов','Site data'),'permissions'))
 update('#addressTools',(S.mini&&S.mini!==S.shorts?'<input id="miniSound" type="range" min="0" max="100" aria-label="'+t('Громкость мини-плеера','Player volume')+'" title="'+t('Громкость мини-плеера','Player volume')+'">':'')+(S.shortsActive?autoShortsButton():'')+(S.split&&!on('splitBar',true)?b('panel-top','splitBar',t('Показать строку адресов','Show address strip')):'')+(A.url&&on('shotBtn',true)?b('camera','fullShot',t('Снимок всей страницы','Full page screenshot')+' · Ctrl+Shift+S'):'')+(A.url?b('picture-in-picture-2','pip',miniTitle()+' · Alt+P','',S.mini===A.id?'sel':''):'')+(S.split?b('arrow-left-right','swap',t('Обменять','Swap'))+b('columns-2','unsplit',t('Одна вкладка','Single view'),'','pink'):'')+(S.loginAvailable?btn(t('Заполнить вход','Fill login'),'vault','current','soft signIn'):S.hasVault&&A.url?b('key-round','vault',t('Мои аккаунты','My accounts'),'current'):'')+(A.zoom!==1?btn(Math.round(A.zoom*100)+'%','zoom','0','ico'):'')+b('bookmark','mark',t('В закладки','Bookmark')+' · Ctrl+D','',S.marked?'sel':'',!A.url))
 update('#tools',shieldButton()+b('languages','translate',translateTitle()+' · Alt+T','',S.translating||S.translated?'sel':'',!A.url)+extButtons()+['extensions','downloads'].filter(x=>on(x+'Btn',true)).map(x=>pb(x,x==='extensions'?'':'optional')).join('')+`<button class="profile" data-panel="profiles" title="${esc(S.name)}">${S.guest?ico('venetian-mask'):esc(S.name.slice(0,1).toUpperCase())}</button>`+pb('menu')+(on('right')?railButton():''))
 if(searchBox&&lastActive!==A.id)hideSuggestions()
 const addr=$('#url')
 addr.placeholder=t('Поиск или адрес сайта','Search or enter an address')
 if(document.activeElement!==addr||lastActive!==A.id)addr.value=A.url
 $('#rail').hidden=!on('rail',true)
 update('#rail',b('layout-dashboard','new',t('Новая вкладка','New tab'),'',!A.url?'sel':'')+pb('spaces')+'<i class="divider"></i>'+['marks','history','downloads','notes','split'].map(p=>pb(p)).join('')+quickApps()+'<div class="grow"></div>'+(on('mascot',true)?`<button data-panel="aya" title="${t('Аяна','Ayana')}">${avatar(A.error?2:A.busy?3:face)}</button>`:pb('aya'))+pb('settings'))
 if(lastActive!==A.id)document.querySelector('.tab.active')?.scrollIntoView({block:'nearest',inline:'nearest'})
 lastActive=A.id
}
const seasons=['winter','spring','summer','autumn']
// Calendar days use the local clock, including the two dates across New Year.
const holidays=[
 {key:'newyear',days:[1231,101],season:'winter',name:['Новый год','New Year'],date:['31 дек — 1 янв','Dec 31 – Jan 1'],greeting:['С Новым годом!','Happy New Year!']},
 {key:'christmas',days:[107,1225],seasonFX:false,season:'winter',name:['Рождество','Christmas'],date:['7 янв и 25 дек','Jan 7 and Dec 25'],greeting:['С Рождеством!','Merry Christmas!']},
 {key:'valentine',days:[214],season:'spring',name:['День влюблённых','Valentine’s Day'],date:['14 февраля','February 14'],greeting:['С Днём влюблённых!','Happy Valentine’s Day!']},
 {key:'march',days:[308],season:'spring',name:['8 Марта','Women’s Day'],date:['8 марта','March 8'],greeting:['С 8 Марта!','Happy Women’s Day!']},
 {key:'cosmos',days:[412],seasonFX:false,season:'spring',name:['День космонавтики','Cosmonautics Day'],date:['12 апреля','April 12'],greeting:['С Днём космонавтики!','Happy Cosmonautics Day!']},
 {key:'mayday',days:[501],season:'spring',name:['Первомай','May Day'],date:['1 мая','May 1'],greeting:['С Первомаем!','Happy May Day!']},
 {key:'carnival',days:[601],season:'summer',name:['День защиты детей','Children’s Day'],date:['1 июня','June 1'],greeting:['С Днём защиты детей!','Happy Children’s Day!']},
 {key:'kupala',days:[707],season:'summer',name:['Иван Купала','Kupala Night'],date:['7 июля','July 7'],greeting:['С праздником Ивана Купалы!','Happy Kupala Night!']},
 {key:'knowledge',days:[901],season:'autumn',name:['День знаний','Knowledge Day'],date:['1 сентября','September 1'],greeting:['С Днём знаний!','Happy Knowledge Day!']},
 {key:'birthday',days:[1011],seasonFX:false,season:'autumn',name:['День рождения Аяны','Ayana’s birthday'],date:['11 октября','October 11'],greeting:['У меня день рождения!','It’s my birthday!']},
 {key:'halloween',days:[1031],season:'autumn',name:['Хэллоуин','Halloween'],date:['31 октября','October 31'],greeting:['С Хэллоуином!','Happy Halloween!']}
]
function holidayFor(date){
 const day=(date.getMonth()+1)*100+date.getDate()
 return holidays.find(h=>h.days.includes(day))?.key
}
function holidayArt(src){
 return holidays.find(h=>src==='scene-'+h.key+'.webp')
}
let gallerySeason=''
const seasonNames=()=>[t('Зима','Winter'),t('Весна','Spring'),t('Лето','Summer'),t('Осень','Autumn')]
function seasonFor(date){
 const mode=wallpaperMode()
 const name=mode.split('-')[0]
 return seasons.includes(name)?name:seasons[Math.floor((date.getMonth()+1)%12/3)]
}
function motionOK(){
 return !document.body.classList.contains('quiet')&&!matchMedia('(prefers-reduced-motion: reduce)').matches
}
function decorate(date,src){
 const holiday=holidayArt(src)
 const season=src&&on('seasonDecor',true)&&wallpaperMode()!=='custom'?(holiday?.season||seasonFor(date)):''
 const rain=src==='scene-autumn-night.webp'
 document.body.classList.toggle('windowRain',rain)
 if(document.body.dataset.season!==season)document.body.dataset.season=season
 document.querySelectorAll('.seasonFX').forEach(el=>{
  const small=!!el.closest('#menuScene')
  const active=season&&motionOK()&&!rain&&holiday?.seasonFX!==false
  const scene=active?src:''
  if(el.dataset.scene===scene)return
  el.dataset.scene=scene
  el.replaceChildren()
  if(!active)return
  const count=small?6:holiday?9:15
  for(let i=0;i<count;i++){
   const part=document.createElement('i')
   const x=(i*37%98)
   part.style.cssText='left:'+(x>61&&x<89?(i%2?x-36:91+i%7):x)+'%;--size:'+(4+(i*13)%6)+'px;--drift:'+(i%2?-26:23)+'px;--speed:'+([12,8,24,12,8,12][i%6])+'s;animation-delay:-'+((i+1)*5.11%14)+'s'
   el.append(part)
  }
  // The holiday films already include their own fireworks and flying silhouettes.
  if(holiday||!src.startsWith('scene-'))return
  const night=['night','evening'].includes(document.body.dataset.tone)
  for(let i=0;i<(small?1:night?2:3);i++){
   const detail=document.createElement('b')
   detail.className=night?'meteor':'swallow'
   detail.style.setProperty('--order',i)
   el.append(detail)
  }
 })
}
const phases=['morning','day','evening','night']
const sceneNames=()=>[t('Утро','Morning'),t('День','Day'),t('Вечер','Evening'),t('Ночь','Night')]
function phase(hour){return hour<5||hour>=22?'night':hour<12?'morning':hour<18?'day':'evening'}
function wallpaperMode(){
 const v=g('wallMode',D.wallPath?'custom':'auto')
 if(v==='custom'&&D.wallPath)return v
 if(holidays.some(h=>h.key===v)||['classic','clock','calendar'].includes(v)||seasons.includes(v)||phases.includes(v))return v
 return seasons.some(s=>phases.some(p=>s+'-'+p===v))?v:'auto'
}
function wallKey(hour,n){
 const mode=wallpaperMode()
 if(mode==='auto')return (on('holidays',true)&&holidayFor(n))||seasonFor(n)+'-'+phase(hour)
 if(mode==='clock')return phase(hour)
 if(mode==='calendar')return seasonFor(n)
 return mode
}
function assetKey(key){return key==='spring-morning'?'morning':key}
function sceneSource(hour,n=new Date()){
 if(!on('decor',true))return ''
 if(S.guest)return on('mascot',true)?(hour>=6&&hour<22?'inc-dusk.webp':'inc-midnight.webp'):''
 const mode=wallpaperMode()
 if(mode==='custom')return D.wallPath
 if(!on('mascot',true))return ''
 if(mode==='classic')return 'night.png'
 return 'scene-'+assetKey(wallKey(hour,n))+'.webp'
}
function artworkOptions(){
 const mode=wallpaperMode(),names=sceneNames(),date=new Date(),current=wallKey(date.getHours(),date)
 const which=gallerySeason||seasonFor(date)
 const choice=(v,content,cl='')=>`<button class="wallChoice ${cl}" ${attrs('scene',v)} aria-pressed="${mode===v}">${content}${mode===v?ico('check','chosen'):''}</button>`
 const auto=choice('auto',ico('clock')+`<span class="grow">${t('По сезону и времени суток','Season and time of day')}</span>`,'wallAuto')
 const slots=seasons.map((key,i)=>`<button ${attrs('wallSeason',key)} aria-pressed="${which===key}">${seasonNames()[i]}</button>`).join('')
 const preview=(key,label,cl='')=>choice(key,`<img src="thumb-${assetKey(key)}.webp" alt=""><span>${label}</span>`,'wallTile '+cl+(mode==='auto'&&current===key?' wallNow':''))
 const cells=phases.map((key,i)=>preview(which+'-'+key,names[i],'yearTile')).join('')
 const festive=holidays.map(h=>preview(h.key,`${t(...h.name)}<small>${t(...h.date)}</small>`,'holidayTile')).join('')
 const classicTime=phases.map((key,i)=>preview(key,names[i],'oldTile')).join('')
 const classicSeason=seasons.map((key,i)=>preview(key,seasonNames()[i],'seasonTile')).join('')
 const personal=S.guest?'':h(t('Мои фоны','My wallpapers'))+
  '<div class="wallTools">'+btn(t('Добавить из файла','Add from file'),'wall','','soft')+btn(t('Вставить','Paste'),'pictureRead','','soft')+'</div>'+
  p(t('PNG, JPG, GIF или WebP до 12 МБ. Можно вставить картинку через Ctrl+V.','PNG, JPG, GIF or WebP up to 12 MB. Paste an image with Ctrl+V.'))+
  '<div class="myWalls">'+(D.walls||[]).map((w,i)=>{
   const label=t('Фон ','Wallpaper ')+(i+1),active=mode==='custom'&&w.url===D.wallPath
   return '<div><button class="wallShot" '+attrs('wallSelect',w.key)+' aria-label="'+label+'" aria-pressed="'+active+'"><img loading="lazy" decoding="async" alt="" src="'+esc(w.url)+'"></button><div class="line"><small class="grow">'+(active?t('Выбран','Selected'):label)+'</small>'+b('download','wallExport',t('Сохранить как','Save as'),w.key)+b('trash','wallDelete',t('Удалить фон','Remove wallpaper'),w.key)+'</div></div>'
  }).join('')+'</div>'
 const old=mode==='clock'||mode==='calendar'||phases.includes(mode)||seasons.includes(mode)
 return personal+h(t('Фон новой вкладки и меню','New tab and menu background'))+auto+
  `<div class="seasonRow" role="group" aria-label="${t('Сезон','Season')}">${slots}</div><div class="wallGrid yearGrid">${cells}</div>`+
  p(t('Нажмите на картинку, чтобы закрепить её. Автосмена по местному времени — 05:00, 12:00, 18:00 и 22:00.','Select a picture to pin it. Automatic changes at 05:00, 12:00, 18:00 and 22:00 local time.'))+
  toggle('liveScene',t('Живые GIF с Аяной','Animated Ayana GIFs'),true)+toggle('seasonDecor',t('Сезонные эффекты','Seasonal effects'),true)+toggle('motion',t('Плавные анимации','Smooth animations'),true)+
  h(t('Праздничные фоны','Holiday backgrounds'))+
  toggle('holidays',t('Включать по календарю','Show on holidays'),true)+
  p(t('Работает в режиме «По сезону и времени суток». Закреплённый фон останется на месте.','Applies in “Season and time of day” mode. Pinned images stay in place.'))+
  `<div class="wallGrid holidayGrid">${festive}</div>`+
  `<details class="oldGallery" ${old?'open':''}><summary>${t('Прежние коллекции','Earlier collections')}</summary>${choice('clock',ico('clock')+t('По времени суток','By time of day'),'wallAuto')}<div class="wallGrid">${classicTime}</div>${choice('calendar',ico('calendar-days')+t('По времени года','By season'),'wallAuto')}<div class="wallGrid">${classicSeason}</div></details>`+
  `<div class="wallTools">${choice('classic',t('Классика','Classic'),'soft')}</div>`+
  (!on('decor',true)||!on('mascot',true)?p(t('Для сцен с Аяной включите иллюстрации и показ Аяны.','Enable illustrations and Ayana to see the scenes.')):'')+
  (S.guest?p(t('В инкогнито с 06:00 до 22:00 Аяна в маске. С 22:00 до 06:00 включается ночной фон.','In incognito, Ayana wears a mask from 06:00 to 22:00. The night scene runs from 22:00 to 06:00.')):'')
}
function greeting(hour=new Date().getHours(),src=$('#hero').dataset.art){
 if(S.guest)return t('Сегодня я инкогнито','Incognito today')
 const holiday=holidayArt(src)
 if(holiday)return t(...holiday.greeting)
 switch(phase(hour)){
 case 'morning':return t('Доброе утро!','Good morning!')
 case 'day':return t('Добрый день!','Good afternoon!')
 case 'evening':return t('Добрый вечер!','Good evening!')
 default:return t('Доброй ночи!','Good night!')
 }
}
function talk(hour,src){
 const lines=[greeting(hour,src),t('Что сегодня ищем?','What are we looking for?'),t('Ещё одну вкладочку?','One more tab?'),t('Пора потянуться!','Time for a stretch!'),t('Запишем идею?','Got an idea?')]
 update('#talk',on('mascot',true)&&on('speech',true)?`<button data-cmd="talk" class="speech pop">${lines[quote]}${ico('heart')}</button>`:'')
 $('#talk').style.right=g('pos')==='left'?'auto':'9%'
 $('#talk').style.left=g('pos')==='left'?'6%':'auto'
 $('#talk').style.transform='scale('+Number(g('size','1'))+')'
}
let sceneTimer=0,sceneDue=0
const dateFormats={}
const films=new Map(seasons.flatMap(season=>phases.map(time=>{
 const key=season+'-'+time
 return ['scene-'+assetKey(key)+'.webp','life-'+key+'.gif']
})))
for(const {key} of holidays)films.set('scene-'+key+'.webp','life-'+key+'.gif')
function paintScene(el,src,visible=true){
 const film=visible&&!document.hidden&&!el.hasAttribute('data-offscreen')&&motionOK()&&on('liveScene',true)?films.get(src)||'':''
 if(el.dataset.art===src&&el.dataset.film===film)return
 let covered=false
 if(el.id==='hero'&&src!==el.dataset.art&&src&&/^(scene|inc)-/.test(el.dataset.art)&&motionOK()&&visible){
  const old=document.createElement('i')
  old.style.backgroundImage=el.style.backgroundImage
  const last=el.querySelector(':scope > canvas.film')
  if(last){old.append(last);covered=true}
  gifPlayback.release(el)
  el.replaceChildren(old)
  old.onanimationend=()=>{gifPlayback.release(old);old.remove()}
 }else{
  gifPlayback.release(el)
  if(el.id==='hero')el.replaceChildren()
 }
 el.dataset.art=src
 el.dataset.film=film
 el.style.backgroundImage=src&&!(film&&covered)?'url("'+src+'")':''
}
const filmVisibility=new IntersectionObserver(entries=>{
 for(const {target,isIntersecting} of entries){
  target.toggleAttribute('data-offscreen',!isIntersecting)
  if(target.dataset.art)paintScene(target,target.dataset.art,isIntersecting&&!$('#home').hidden)
 }
 gifPlayback.sync()
})
filmVisibility.observe($('#hero'))
function clock(n=new Date()){
 const homeVisible=S.tabs&&!A.url&&!A.error,menu=$('#menuScene')
 if(!homeVisible&&!menu||document.hidden){
  for(const el of [$('#hero'),menu])if(el?.dataset.film)paintScene(el,el.dataset.art,false)
  gifPlayback.stop()
  clearTimeout(sceneTimer);sceneDue=sceneTimer=0;return
 }
 const hour=n.getHours(),src=sceneSource(hour,n),lang=t('ru-RU','en-US')
 const time=String(hour).padStart(2,'0')+':'+String(n.getMinutes()).padStart(2,'0')
 const tone=src.startsWith('scene-')?src.slice(6,-5).split('-').at(-1):''
 if(document.body.dataset.tone!==tone)document.body.dataset.tone=tone
 if(homeVisible){
  $('#banner').classList.toggle('plain',!src)
  paintScene($('#hero'),src)
  if($('#time'))update('#time',time)
  if($('#date')){
   const fmt=dateFormats[lang]??=new Intl.DateTimeFormat(lang,{weekday:'long',day:'numeric',month:'long'})
   const d=fmt.format(n)
   update('#date',ico('calendar-days')+d[0].toUpperCase()+d.slice(1))
  }
  talk(hour,src)
 }
 if(!homeVisible&&$('#hero').dataset.film)paintScene($('#hero'),$('#hero').dataset.art,false)
 if(menu){
  menu.hidden=!src
  paintScene(menu,src)
  update('#menuScene',`<i class="seasonFX" aria-hidden="true"></i><strong>${on('speech',true)&&on('mascot',true)?greeting(hour,src):t('Оформление','Appearance')}</strong><span>${on('clock',true)?time:ico('sliders-horizontal')}</span>`)
 }
 gifPlayback.sync()
 decorate(n,src)
 const due=Math.floor(Date.now()/60000)*60000+60024
 if(sceneDue!==due){
  clearTimeout(sceneTimer);sceneDue=due
  sceneTimer=setTimeout(()=>{sceneDue=0;clock()},Math.max(30,due-Date.now()))
 }
}
document.addEventListener('visibilitychange',()=>clock())
window.addEventListener('focus',()=>clock())
matchMedia('(prefers-reduced-motion: reduce)').addEventListener('change',()=>clock())
new IntersectionObserver(entries=>{
 for(const item of entries)item.target.classList.toggle('still',!item.isIntersecting)
}).observe($('#banner'))
function logo(link){
 let host='';try{host=new URL(link.url).hostname.replace(/^(www|web|en|ru|open|m)\./,'').split('.')[0]}catch{}
 const colors={youtube:'#ff334e',telegram:'#38b7ef',reddit:'#ff6536',twitch:'#ad79ff',spotify:'#1ed760',discord:'#7585ff',vk:'#418fff'}
 return brands[host]?`<svg fill="${colors[host]||'currentColor'}" viewBox="0 0 24 24"><path d="${brands[host]}"/></svg>`:`<strong style="font-size:21px;color:var(--a)">${esc((link.title||host||'?').slice(0,1).toUpperCase())}</strong>`
}
function tasks(){
 return `<div class="todos">${D.todos.map((o,i)=>`<div class="task ${o.done?'done':''}"><input type="checkbox" data-task="${i}" ${o.done?'checked':''}><span class="grow">${esc(o.text)}</span>${b('x','delTodo',t('Удалить','Delete'),i)}</div>`).join('')}<div class="inline taskAdd">${ico('plus')}<input class="newTodo" maxlength="160" placeholder="${t('Добавить задачу','Add task')}"></div></div>`
}
const note=()=>`<textarea class="note" maxlength="100000" placeholder="${t('Записать мысль…','Write something…')}">${esc(D.note)}</textarea>`
function errorDetails(code){
 switch(code){
 case 'ConnectionAborted':case 'ConnectionReset':
  return ['offline',t('Соединение прервалось','Connection interrupted'),
   t('Связь с сайтом оборвалась во время загрузки. Попробуйте открыть страницу ещё раз.','The connection was lost while the page was loading. Try opening it again.')]
 case 'Disconnected':
  return ['offline',t('Нет подключения к интернету','You’re offline'),
   t('Проверьте Wi-Fi или сетевой кабель. Когда связь восстановится, обновите страницу.','Check your Wi-Fi or network cable. Reload the page when you’re back online.')]
 case 'HostNameNotResolved':
  return ['searching',t('Не удалось найти сайт','Site not found'),
   t('Проверьте, нет ли опечатки в адресе. Если адрес верный, проверьте подключение к интернету.','Check the spelling of the address. If it’s correct, check your internet connection.')]
 case 'HTTP 404':case 'HTTP 410':
  return ['searching',t('Страница не найдена','Page not found'),
   t('Возможно, страница переехала или её удалили. Проверьте адрес ссылки.','This page may have moved or been removed. Check the link address.')]
 case 'Timeout':case 'HTTP 408':case 'HTTP 504':
  return ['waiting',t('Сайт долго не отвечает','The site took too long to respond'),
   t('Время ожидания истекло. Подождите немного и попробуйте снова.','The request timed out. Wait a moment and try again.')]
 case 'HTTP 429':
  return ['waiting',t('Слишком много запросов','Too many requests'),
   t('Сайт временно ограничил доступ. Попробуйте вернуться через несколько минут.','The site has temporarily limited your requests. Try again in a few minutes.')]
 case 'ServerUnreachable':case 'CannotConnect':
  return ['offline',t('Не удалось подключиться','Can’t connect to the site'),
   t('Сервер недоступен. Проверьте, открываются ли другие сайты, и повторите попытку.','The server is unreachable. Check whether other sites open, then try again.')]
 case 'RedirectFailed':
  return ['searching',t('Ошибка переадресации','Redirect failed'),
   t('Сайт перенаправляет запросы по кругу или отправляет на недоступный адрес. Проверьте ссылку.','The site may be redirecting in a loop or to a missing address. Check the link.')]
 case 'Process stopped':
  return ['repair',t('Вкладка перестала отвечать','This tab has stopped responding'),
   t('Процесс страницы завершился. Откройте её заново, чтобы продолжить.','The page process stopped. Reload this tab to continue.')]
 case 'HTTP 403':case 'HTTP 401':
  return ['repair',t('Доступ ограничен','Access restricted'),
   t('Сайт не разрешил открыть эту страницу. Возможно, потребуется войти в аккаунт.','The site denied access to this page. You may need to sign in.')]
 default:
  if(code.startsWith('HTTP 5')||code==='ErrorHttpInvalidServerResponse')
   return ['repair',t('Ошибка на сервере','Server error'),
    t('Сервер не смог обработать запрос. Попробуйте зайти чуть позже.','The server couldn’t handle the request. Please try again later.')]
  return ['repair',t('Страница не открылась','This page couldn’t load'),
   t('Попробуйте обновить страницу или проверить её адрес.','Try reloading the page or checking its address.')]
 }
}
function drawFailure(selector,page,paired){
 const el=$(selector)
 const popped=!!page&&S.shorts===page.id
 el.hidden=!page?.error&&!popped
 el.classList.toggle('paired',!!paired)
 if(el.hidden){update(selector,'');return}
 if(popped){
  update(selector,`<div class="shortsAway">${ico('picture-in-picture-2')}<h2>${t('Shorts в мини-плеере','Shorts in mini-player')}</h2>${btn(t('Вернуть во вкладку','Back to tab'),'returnVideo')}</div>`)
  return
 }
 let host=''
 try{host=new URL(page.url).hostname}catch{}
 const [art,heading,hint]=errorDetails(page.error)
 const showArt=on('mascot',true)&&on('decor',true)
 const secondary=page.id===A.id&&S.back&&art!=='searching'
  ? btn(t('Назад','Go back'),'back','','soft')
  : btn(t('Проверить адрес','Check address'),'editAddress',page.id,'soft')
 const content=`<div class="lost pop ${showArt?'':'minimal'}">
  ${showArt?`<div class="lost-art" aria-hidden="true"><div class="lost-sprite ${art}"></div></div>`:''}
  <div class="lost-text">
   <div class="lost-host">${ico('globe')}<bdi class="cut">${esc(host||'AyanaBrowser')}</bdi></div>
   <h1>${heading}</h1><p>${hint}</p>
   <div class="lost-actions"><button class="primary" ${attrs('retry',page.id)}>${ico('rotate-cw')}${t('Повторить','Try again')}</button>${secondary}</div>
   <code class="lost-code">${esc(page.error)}</code>
  </div></div>`
 update(selector,content)
}
let visibleTiles
function home(){
 $('#home').hidden=!!A.url||!!A.error
 const other=S.tabs.find(o=>o.id===S.split)
 drawFailure('#error',A,other)
 drawFailure('#other-error',other,other)
 if(A.url||A.error){clock();return}
 update('#custom',ico('sliders-horizontal'))
 $('#custom').title=t('Оформление','Appearance')
 update('#greet',(on('clock',true)?'<div id="time"></div>':'')+(on('date',true)?'<button id="date" data-panel="calendar"></button>':'')+(on('search',true)?`<div class="search">${ico('search')}<input id="query" placeholder="${t('Что будем искать?','What should we search for?')}" autocomplete="off"><button data-cmd="aiSearch" title="Google · AI Mode" aria-label="Google AI Mode">${ico('sparkles')}</button><button data-cmd="search" title="Enter">${ico('arrow-right')}</button></div>`:''))
 clock()
 if(visibleTiles!==D.quick){
  visibleTiles=D.quick
  const speed=D.speed??(Object.keys(D.quickArt||{}).length>0)
  update('#quick',on('quick',true)?head('layout-grid',t('Быстрый доступ','Quick access'),b('pencil','panel',t('Изменить','Edit'),'quick'))+widgetSlots('quickWidgets')+`<div class="links ${speed?'speed':''}">${D.quick.map(x=>tile(x,speed)).join('')}<button class="link add" data-panel="quick">${ico('plus')}<span>${t('Добавить','Add')}</span></button></div>`:'')
 }
 const card=(k,ic,name,content,def=true,end='')=>on(k,def)?`<section class="card">${head(ic,name,end)}${content}</section>`:''
 update('#widgets',card('notes','notebook-pen',t('Заметки','Notes'),note(),true,b('expand','panel',t('Открыть','Open'),'notes'))+
 card('todos','list-checks',t('Мои задачи','My tasks'),tasks(),true,`<small>${D.todos.filter(x=>x.done).length} / ${D.todos.length}</small>`)+
 card('stats','chart-no-axes-column',t('Статистика','Statistics'),[[t('Открыто вкладок','Open tabs'),S.tabs.length],[t('Посещено страниц','Pages visited'),S.visits],[t('Заблокировано запросов','Blocked requests'),S.blocked]].map(([l,n])=>`<div class="stats">${l}<b>${n}</b></div>`).join(''))+
 card('closed','rotate-ccw-clock',t('Недавно закрытые','Recently closed'),list(D.closed.slice(0,3),'',true),false))
}
function render(){
 document.documentElement.lang=t('ru','en')
 const tint=g('accent',on('light')?'#b92669':'#ff92b9')
 document.body.style.setProperty('--a',/^#[\da-f]{6}$/i.test(tint)?tint:'#ff92b9')
 document.body.className=['light','compact','right'].filter(k=>on(k)).join(' ')+(S.full?' full':'')+(on('eco')||!on('motion',true)||!on('decor',true)?' quiet':'')
 chromeUI();home();syncWidgets();layout()
}
function toast(text,mood=0){
 const el=$('#toast');clearTimeout(toastTimer)
 el.hidden=false;el.className=A.url?'high':''
 el.innerHTML=(on('alerts',true)?avatar(mood,A.url?30:41):'')+`<span>${esc(text)}</span>`
 toastTimer=setTimeout(()=>el.hidden=true,3200)
}


function bookmarkIcon(x){
 const img=x.icon||D.quickArt?.[x.url]||S.tabs.find(tab=>tab.url===x.url)?.icon
 return `<span class="markIcon">${img?`<img loading="lazy" src="${esc(img)}" alt="">`:logo({...x,title:x.site||title(x)})}</span>`
}
function historyRows(){
 const icons=new Map()
 const origin=url=>{try{return new URL(url).origin}catch{return ''}}
 for(const item of [...S.tabs,...D.closed])if(item.icon)icons.set(origin(item.url),item.icon)
 for(const [url,path] of Object.entries(D.quickArt||{}))if(!icons.has(origin(url)))icons.set(origin(url),path)
 return list(D.history.map(x=>{
  if(x.icon)return x
  const icon=icons.get(origin(x.url))
  if(icon)return {...x,icon}
  let site=''
  try{site=new URL(x.url).hostname.replace(/^www\./,'')}catch{}
  return {...x,site}
 }),'delHistory',true)
}
function list(items,del='',withIcons=false){
 return items.map(x=>`<div class="line" data-filter="${esc(x.title+' '+x.url)}"><button class="row" ${attrs('open',x.url)} title="${esc(x.url)}">${del==='delMark'||withIcons?bookmarkIcon(x):ico('globe')}<span class="grow"><span class="cut">${esc(title(x))}</span><small class="cut">${esc(x.date?x.date+' · ':'')}${esc(x.url)}</small></span></button>${del?b('x',del,t('Удалить','Delete'),x.url):''}</div>`).join('')||empty()
}
const field=(id,ph,val='',type='text')=>`<input class="field" id="${id}" type="${type}" placeholder="${esc(ph)}" value="${esc(val)}" autocomplete="off">`
const filter=()=>field('filter',t('Поиск…','Search…'))
const h=s=>`<h3>${esc(s)}</h3>`,p=s=>`<p>${esc(s)}</p>`
const pref=(key,label,val='',type='text')=>`<label class="small">${label}<input type="${type}" class="field" data-pref="${key}" value="${esc(g(key,val))}" autocomplete="off"></label>`
const toggle=(key,label,def=false)=>`<label class="toggle">${label}<input data-pref="${key}" type="checkbox" ${on(key,def)?'checked':''}></label>`
const select=(key,label,opts,def='')=>`<label class="small">${label}<select class="field" data-pref="${key}">${opts.map(([val,n])=>`<option value="${esc(val)}" ${g(key,def)==val?'selected':''}>${esc(n)}</option>`).join('')}</select></label>`
const pr=(key,hint='')=>row(...labels()[key],'panel',key,hint)
const prs=keys=>keys.split(' ').map(k=>pr(k)).join('')
const zoom=()=>`<div class="line">${b('minus','zoom','−','-')}${btn(Math.round(A.zoom*100)+'%','zoom','0','soft')}${b('plus','zoom','+','+')}<span class="grow"></span>${b('maximize','full','F11')}</div>`
function panelHTML(){
 const items=dialog[panel]||[],x=S.tabs.find(o=>o.id===target)||A
 const del=t('Удалить','Remove'),add=t('Добавить','Add'),refresh=t('Обновить','Refresh'),web=!!A.url
 const webtools=()=>!web?p(t('Откройте сайт для доступа к инструментам страницы.','Open a site for page tools.')):
 row('camera',t('Снимок всей страницы','Full page screenshot'),'fullShot','','Ctrl+Shift+S')+row('image',t('Снимок видимой части','Visible area screenshot'),'shot')+row('file-down',t('Сохранить в PDF','Save to PDF'),'pdf')+row('printer',t('Печать','Print'),'print','','Ctrl+P')+pr('reader')+pr('qr')+row('picture-in-picture-2',miniTitle(),'pip','','Alt+P')+row('volume-2',A.muted?t('Включить звук','Unmute'):t('Выключить звук','Mute'),'mute')+row('code-xml','DevTools','dev')
 switch(panel){
 case 'spotify':return musicPanel()
 case 'controls':return workspaceOptions()
 case 'menu':return editableMenu(web)
 case 'menuEdit':return menuEditor()
 case 'palette':return filter()+'<div id="commands">'+row('rotate-ccw',t('Вернуть вкладку','Reopen tab'),'undo')+row('moon',t('Усыпить фоновые вкладки','Unload background tabs'),'hibernate')+prs('tabs marks history downloads spaces profiles notes tasks tools extensions settings keys privacy sources appearance password aya split')+webtools()+'</div>'
 case 'tools':return webtools()+prs('aya password tasks')+h(t('Открывать набор сайтов','Launch a set of websites'))+p(t('До 10 URL, каждый с https:// на отдельной строке.','Up to 10 URLs, each starting with https:// on its own line.'))+`<textarea class="field" rows="3" data-pref="batch">${esc(g('batch'))}</textarea>`+btn(t('Открыть набор','Launch set'),'batch')+h(t('Буфер обмена','Clipboard'))+btn(t('Прочитать текст','Read text'),'paste','','soft')+' '+btn(t('Вставить картинку','Paste image'),'pictureRead','','soft')+`<div id="clip" class="read">${esc(clip)}</div>`
 case 'tabs':case 'split':{
  if(panel==='split'&&!A.url)return p(t('Откройте два сайта в разных вкладках.','Open two sites in different tabs.'))
  const groups=S.tabs.filter(o=>panel==='tabs'||(o.url&&o.id!==A.id)).sort((a,b)=>(a.space+a.group).localeCompare(b.space+b.group))
  return (panel==='split'?splitOptions():'')+filter()+(panel==='tabs'?toggle('vertical',t('Вертикальные вкладки','Vertical tabs'))+pr('closed','Ctrl+Shift+T'):S.split?btn(t('Выключить разделение','Stop split'),'unsplit'):'')+
  (groups.map(o=>`<div class="line" data-filter="${esc(title(o)+o.url+o.group)}"><button class="row ${o.id===A.id?'sel':''}" ${attrs(panel==='tabs'?'select':'split',o.id)}>${fav(o)}<span class="grow"><span class="cut">${esc(title(o))}</span><small>${esc(o.space+' '+o.group)}</small></span></button>${b('ellipsis','tabMenu',t('Действия','Actions'),o.id)}${b('x','close',del,o.id)}</div>`).join('')||p(t('Откройте второй сайт.','Open a second site.')))
 }
 case 'tab':return h(title(x))+row('expand',t('В отдельное окно','Move to new window'),'detach',x.id)+row('pin',x.pin?t('Открепить','Unpin'):t('Закрепить','Pin'),'pin',x.id)+row('copy',t('Дублировать','Duplicate'),'duplicate',x.id)+row('volume-2',x.muted?t('Включить звук','Unmute'):t('Выключить звук','Mute'),'mute',x.id)+row('moon',t('Усыпить','Sleep'),'sleep',x.id)+(x.id!==A.id&&web&&x.url?row('columns-2',t('Открыть рядом','Open side by side'),'split',x.id):'')+row('x',t('Закрыть','Close'),'close',x.id)+h(t('Группа','Group'))+field('group',t('Название группы','Group name'),x.group)+btn(t('Сохранить','Save'),'group',x.id)+h(t('Переместить','Move to'))+S.spaces.map(s=>row('layers',s,'moveSpace',s)).join('')
 case 'spaces':return S.spaces.map(s=>`<div class="line">${row(s===S.space?'check':'layers',s,'space',s,S.tabs.filter(o=>o.space===s).length)}${S.spaces.length>1?b('trash','removeSpace',del,s):''}</div>`).join('')+h(t('Новое пространство','New workspace'))+field('spaceName',t('Название','Name'))+btn(add,'addSpace')
 case 'shortsSide':return shortsPanel()
 case 'telegramSide':return p(t('Открываю Telegram Web…','Opening Telegram Web…'))
 case 'marks':return (web?row('languages',translateTitle(),'translate'):'')+filter()+pr('sources')+list(D.marks,'delMark')
 case 'history':return filter()+row('trash',t('Очистить историю','Clear history'),'clearHistory')+p(t('Последние 500 посещений','Last 500 visits'))+historyRows()
 case 'closed':return row('rotate-ccw',t('Вернуть последнюю','Reopen last'),'undo','','Ctrl+Shift+T')+list(D.closed,'',true)
 case 'notes':return notebook()+h(t('Мои задачи','My tasks'))+tasks()
 case 'quickEdit':{
  const x=D.quick.find(o=>o.url===target)
  return x?field('qname',t('Название','Name'),x.title)+field('qurl','https://',x.url)+btn(t('Сохранить','Save'),'quickSave')+row('trash',t('Убрать из быстрого доступа','Remove shortcut'),'quickRemove'):p(t('Плитка удалена','Shortcut removed'))
 }
 case 'quick':return widgetEditor('quickWidgets')+h(t('Сайты','Sites'))+field('qname',t('Название','Name'))+field('qurl','https://',A.url)+btn(add,'addQuick')+list(D.quick,'delQuick')
 case 'downloads':return items.map(o=>`<div class="card"><div>${esc(o.file)}</div><small>${esc(o.state==='Interrupted'?(o.reason==='UserCanceled'?t('Отменено','Canceled'):t('Прервано · ','Interrupted · ')+o.reason):o.state==='Completed'?t('Скачано','Completed'):t('Скачивание','Downloading'))} · ${(o.bytesReceived/1048576).toFixed(2)} MB</small><progress value="${o.bytesReceived}" max="${o.totalBytesToReceive||1}"></progress><div class="line">${o.state==='Completed'?b('folder','reveal',t('Открыть папку','Show in folder'),o.id):o.canResume?b('play','resume','▶',o.id):o.state==='InProgress'?b('pause','pause','II',o.id)+b('x','cancel',del,o.id):''}</div></div>`).join('')||empty()
 case 'tasks':return btn(refresh,'tasks')+' '+btn(t('Усыпить фоновые','Unload background'),'hibernate','','soft')+h(t('Рабочая память','Working set')+' · '+items.reduce((sum,o)=>sum+o.mb,0)+' MB')+items.map(o=>`<div class="row"><small>${o.pid}</small><span class="grow">${esc(o.type)}</span><b>${o.mb} MB</b></div>`).join('')+pr('tabs')
 case 'extensions':return S.guest?p(t('В окне инкогнито расширения выключены.','Disabled for guests.')):extCards(items)+'<div id="storeCard">'+storeBox()+'</div>'+p(t('Откройте страницу расширения в Chrome Web Store и нажмите «Установить в Ayana». Доступны расширения Manifest V3 в пределах API WebView2.','Open an extension in the Chrome Web Store and select Install in Ayana. Supports Manifest V3 within WebView2 API limits.'))+row('puzzle',t('Открыть Chrome Web Store','Open Chrome Web Store'),'open','https://chromewebstore.google.com/category/extensions')+toggle('developer',t('Режим разработчика','Developer mode'))+(on('developer')?btn(t('Загрузить из папки','Load folder'),'install'):'')
 case 'picture':return '<img class="clipPhoto" src="'+esc(clipPhoto)+'" alt="">'+(S.guest?'':btn(t('Сохранить как фон','Save as wallpaper'),'pictureWall'))+' '+btn(t('Сохранить в файл','Save to file'),'pictureSave','','soft')+p(t('Ctrl+V заменит изображение.','Press Ctrl+V to replace this image.'))
 case 'profiles':return items.map(o=>'<div class="line identityRow">'+row(o.locked?'lock':o.id===S.profile?'check':'user',o.name,'switch',o.id,o.id===S.profile?t('Текущий','Current'):o.inUse?t('Открыт','Open'):'')+(S.guest?'':b('trash','deleteProfile',o.inUse?t('Сначала закройте окна этого профиля','Close this profile’s windows first'):t('Удалить профиль ','Delete profile ')+o.name,o.id,'',o.inUse))+'</div>').join('')+(S.guest?'':p(t('Для удаления откройте другой профиль и закройте все окна удаляемого.','To delete a profile, switch to another one and close all windows of the profile you want to delete.')))+row('venetian-mask',t('Новое окно инкогнито','New incognito window'),'guest')+field('profileName',t('Имя профиля','Profile name'))+btn(t('Создать','Create'),'createProfile')+(S.guest?'':' '+btn(t('Переименовать','Rename'),'renameProfile','','soft')+row('key-round',items.find(o=>o.id===S.profile)?.locked?t('Снять пароль','Remove lock'):t('Пароль при входе','Set startup password'),'lock')+p(t('Пароль проверяется при открытии профиля. Это локальная блокировка интерфейса.','The password locks the interface when opening this profile.'))+h(t('Копия данных оболочки','Application backup'))+p(t('Вкладки, закладки, история, заметки и настройки. Восстановление под той же учётной записью Windows. Без паролей сайтов и cookies.','Tabs, bookmarks, history, notes and settings. Restore on this Windows account. Excludes website credentials and cookies.'))+row('archive',t('Сохранить копию','Back up'),'backup')+row('archive',t('Восстановить','Restore'),'restoreBackup'))
 case 'sources':return wizard(items)
 case 'settings':return pr('controls')+toggle('updates',t('Проверять обновления раз в сутки','Check for updates daily'),true)+h(t('Браузер по умолчанию','Default browser'))+(S.chosen?p(t('AyanaBrowser открывает ссылки HTTP и HTTPS.','AyanaBrowser opens HTTP and HTTPS links.')):btn(t('Выбрать в Windows','Choose in Windows'),'chooseDefault')+toggle ('noDefault',t('Не предлагать при запуске','Hide startup prompt')))+h(t('Язык и звук','Language and sound'))+toggle('tabSound',t('Звук открытия и закрытия вкладок','Tab sounds'),true)+translateTarget()+select('lang','Язык / Language',[['ru','Русский'],['en','English']],'ru')+prs('appearance profiles privacy password keys extensions sources')+h(t('Поиск','Search'))+select('engine',t('Поисковая система','Search engine'),[['https://www.google.com/search?q={q}','Google'],['https://www.google.com/search?udm=50&q={q}',t('Google · Нейропоиск','Google · AI Mode')],['https://ya.ru/search/?text={q}','Яндекс'],['https://duckduckgo.com/?q={q}','DuckDuckGo'],['https://www.bing.com/search?q={q}','Bing'],['https://search.brave.com/search?q={q}','Brave']])+
 (S.guest?'':toggle('rememberSearch',t('Запоминать запросы','Remember searches'),true)+row('trash',t('Очистить запросы','Clear searches'),'clearSearch'))+toggle('suggest',t('Подсказки при вводе','Search suggestions'),true)+(S.guest?'':toggle('onlineSuggest',t('Запрашивать подсказки у поисковика','Get suggestions from search provider'),true)+p(t('При включении текст запроса передаётся выбранному поисковику по мере ввода.','When enabled, search text goes to your search provider as you type.')))+
 pref('engine',t('Свой URL с {q}','Custom URL with {q}'),g('engine','https://www.google.com/search?q={q}'))+
 h(t('Запуск и память','Startup and memory'))+toggle('restore',t('Возвращать вкладки','Restore session'),true)+toggle('warm',t('Запускать движок сайтов заранее','Warm up site engine'))+toggle('lazyTabs',t('Загружать восстановленные вкладки при выборе','Load restored tabs on selection'),true)+toggle('preload',t('Предзагрузка двух вкладок при запуске','Preload two more tabs at startup'))+toggle('eco',t('Экономия энергии · сон через 2 мин','Battery saver · sleep after 2 min'))+toggle('low',t('Слабый ПК · до 3 загруженных вкладок','Low memory · target 3 loaded tabs'))+
 pref('sleep',t('Усыплять через N минут · 0 выкл.','Sleep after minutes · 0 off'),'20','number')+pref('limit',t('Лимит загруженных вкладок · 0 выкл.','Loaded tab target · 0 off'),'12','number')+pref('keep',t('Не выгружать · домены через пробел','Keep awake · domains separated by spaces'))+p(t('Выгрузка может сбросить несохранённый ввод. Закрепите важные вкладки.','Sleeping tabs can lose unsaved forms. Pin important tabs.'))+pr('tasks')
 case 'appearance':return pr('controls')+artworkOptions()+toggle('tabMotion',t('Анимации открытия и закрытия вкладок','Animate opening and closing tabs'),true)+h(t('Интерфейс','Interface'))+toggle('tabPreview',t('Предпросмотр вкладок','Tab previews'),true)+toggle('light',t('Светлая тема','Light theme'))+pref('accent',t('Цвет акцента','Accent'),on('light')?'#b92669':'#ff92b9','color')+toggle('vertical',t('Вертикальные вкладки','Vertical tabs'))+toggle('compact',t('Компактный режим','Compact mode'))+toggle('rail',t('Боковая панель','Side rail'),true)+toggle('right',t('Панель справа','Rail on the right'))+toggle('decor',t('Иллюстрации','Illustrations'),true)+toggle('mascot',t('Показывать Аяну','Show Ayana'),true)+toggle('speech',t('Приветствие','Greeting'),true)+toggle('alerts',t('Аяна в уведомлениях','Ayana in alerts'),true)+select('pos',t('Положение приветствия','Greeting position'),[['right',t('Справа','Right')],['left',t('Слева','Left')]])+select('size',t('Масштаб приветствия','Greeting scale'),[['0.85','85%'],['1','100%'],['1.2','120%']],'1')+
 h(t('Виджеты','Widgets'))+[['clock','Часы','Clock'],['date','Дата и календарь','Date and calendar'],['search','Строка поиска','Search bar'],['quick','Быстрый доступ','Quick links'],['notes','Заметки','Notes'],['todos','Задачи','To-do list'],['stats','Статистика','Stats'],['closed','Недавно закрытые','Recently closed']].map(([key,ru,en])=>toggle(key,t(ru,en),key!=='closed')).join('')+h(t('Панель инструментов','Toolbar'))+toggle('homeBtn',t('Домой','Home'),true)+toggle('shieldBtn',t('Защита','Shield'),true)+toggle('extensionsBtn',t('Расширения','Extensions'),true)+toggle('downloadsBtn',t('Загрузки','Downloads'),true)
 case 'privacy':return shieldBox()+toggle('noHistory',t('Не вести журнал Ayana','Disable Ayana history'))+toggle('clear',t('Очищать вкладки и сайты при выходе','Clear tabs and site data on exit'))+pr('permissions')+pr('password')+row('trash',t('Очистить данные сайтов и вкладки','Clear site data and tabs'),'clear')
 case 'permissions':return items.map((o,i)=>`<div class="card">${esc(o.origin)}<p>${esc(o.type+' · '+o.state)}</p>${btn(t('Сбросить','Reset'),'resetPerm',i,'soft')}</div>`).join('')||empty()
 case 'keys':return toggle('gestures',t('Жесты средней кнопкой мыши','Middle-button mouse gestures'))+(on('gestures')?gestureFields():'')+h(t('Клавиатура','Keyboard'))+p(t('Нажмите сочетание с Ctrl или Alt в поле. Новая команда имеет приоритет.','Press a Ctrl or Alt shortcut in the box. A custom command takes priority.'))+field('keys','Ctrl+…')+`<select class="field" id="binding">${['new','close','marks','history','settings','downloads','tasks','palette','aya','toggleRail','pip','translate','none'].map(k=>`<option value="${k}">${labels()[k]?.[1]||({new:t('Новая вкладка','New tab'),close:t('Закрыть','Close'),toggleRail:t('Боковая панель','Sidebar'),pip:t('Мини-плеер','Video pop-out'),translate:t('Перевод и оригинал','Translate and toggle'),none:t('Отключить','Disable')})[k]}</option>`).join('')}</select>`+btn(add,'bind')+Object.keys(D.prefs).filter(k=>k.startsWith('key.')&&g(k)).map(k=>row('x',k.slice(4)+' · '+g(k),'unbind',k)).join('')
 case 'password':return importFiles()+(S.guest?'':toggle('passwords',t('Предлагать сохранение паролей','Offer password saving'),true)+toggle('autofill',t('Подсказывать логин и пароль, заполнять формы','Suggest sign-in and autofill forms'),true))+p(t('За сохранение и подстановку отвечает движок. Отключение сохранения не удаляет старые записи.','Saving and autofill are managed by the engine. Turning saving off keeps existing entries.'))+(S.guest?'':row('trash',t('Удалить пароли и автозаполнение','Clear passwords and autofill'),'clearPasswords'))+h(t('Генератор паролей','Password generator'))+field('generated','',generate())+btn(t('Обновить','Generate'),'generate')+' '+btn(t('Копировать','Copy'),'copyPass','','soft')
 case 'calendar':return calendar()
 case 'reader':return `<h2>${esc(items.title)}</h2><article class="read">${esc(items.text)}</article>`
 case 'qr':return items.data?`<img width="100%" src="data:image/png;base64,${items.data}">`+p(A.url):''
 case 'aya':return assistant()
 }
 return ''
}


function gestureFields(){
 const options=[['back',t('Назад','Back')],['forward',t('Вперёд','Forward')],['new',t('Новая вкладка','New tab')],['reload',t('Обновить','Reload')],['prev',t('Предыдущая вкладка','Previous tab')],['next',t('Следующая вкладка','Next tab')],['undo',t('Вернуть вкладку','Reopen')]]
 return ['left','right','up','down'].map((key,i)=>select('gesture.'+key,['←','→','↑','↓'][i],options,options[i][0])).join('')
}
function generate(){
 const alphabet='abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789!@#$%&*'
 let out=''
 while(out.length<22){const n=crypto.getRandomValues(new Uint8Array(1))[0];if(n<Math.floor(256/alphabet.length)*alphabet.length)out+=alphabet[n%alphabet.length]}
 return out
}
function calendar(){
 let year=now.getFullYear(),month=now.getMonth(),off=(new Date(year,month,1).getDay()+6)%7
 let d=now.toLocaleString(t('ru','en'),{month:'long',year:'numeric'})
 return `<div class="line">${b('arrow-left','month','−','-1')}<b class="grow">${esc(d)}</b>${b('arrow-right','month','+','1')}</div><div style="display:grid;grid-template-columns:repeat(7,1fr);text-align:center;gap:8px;line-height:32px;margin-top:16px">${t('Пн Вт Ср Чт Пт Сб Вс','Mo Tu We Th Fr Sa Su').split(' ').map(x=>'<small>'+x+'</small>').join('')}${'<span></span>'.repeat(off)}${Array.from({length:new Date(year,month+1,0).getDate()},(_,i)=>`<span class="${new Date(year,month,i+1).toDateString()===new Date().toDateString()?'sel':''}">${i+1}</span>`).join('')}</div>`
}
function drawPanel(reset=false){
 if(!panel)return
 if(panel==='extensionView'){extHeader();return}
 let scroll=reset?0:$('#body').scrollTop
 $('#panelHead').innerHTML=ico(labels()[panel][0])+`<span class="grow">${labels()[panel][1]}</span>`+b('x','dismiss',t('Закрыть','Close'))
 if(panel==='menu')$('#panelHead').querySelector('.grow').insertAdjacentHTML('afterend',b('pencil','panel',t('Изменить меню','Edit menu'),'menuEdit'))
 if(panel==='shortsSide')$('#panelHead').textContent='YouTube Shorts'
 $('#body').innerHTML=panelHTML();if(panel==='menu')clock();if(panel==='aya')syncChat(true);$('#body').scrollTop=scroll
}
let railClick=false,menuExit
function dismissPanel(){
 if(!['menu','appearance','settings'].includes(panel)||!motionOK()){show();return}
 if(menuExit)return
 const leaving=panel,drawer=$('#drawer')
 menuExit=drawer.animate([{opacity:1,transform:'none'},{opacity:0,transform:drawer.classList.contains('leftDrawer')?'translateX(-22px)':'translateX(22px)'}],{duration:135,easing:'ease-in',fill:'forwards'})
 menuExit.onfinish=()=>{if(panel===leaving)show()}
}
document.addEventListener('input',e=>{if(e.target.id==='miniSound')post('volume',e.target.value)})
let clipPhoto=''
document.addEventListener('paste',e=>{
 const file=Array.from(e.clipboardData?.files||[]).find(x=>x.type.startsWith('image/'))
 if(!file||!['','picture','appearance','tools'].includes(panel))return
 if(e.target.closest('textarea,[contenteditable=true],input:not(#url):not(#query)'))return
 e.preventDefault()
 if(file.size>12*1024*1024||!/^image\/(png|jpeg|webp|gif)$/.test(file.type)){toast(t('PNG, JPG, GIF или WebP до 12 МБ','PNG, JPG, GIF or WebP up to 12 MB'));return}
 const reader=new FileReader()
 reader.onload=()=>post('picturePaste',reader.result)
 reader.onerror=()=>toast(t('Не удалось прочитать изображение','Could not read the image'))
 reader.readAsDataURL(file)
})
function show(next){
 if(panel==='picture'&&next!=='picture'){post('pictureClear',clipPhoto);clipPhoto=''}
 hideInbox()
 if(menuExit){menuExit.onfinish=null;menuExit.cancel();menuExit=null}
 hideSuggestions()
 if(panel==='spotify'){clearInterval(musicTimer);musicOpen=false}
 if(panel==='sources')post('leaveWizard')
 if(panel==='extensionView')post('extClose')
 extFocus=''
 if(next!=='shortsSide')sideComments=false
 panel=next||''
 if(panel==='appearance')gallerySeason=''
 if(panel==='sources'){
  sourceIndex='0';exportsInfo=null;fileStatus=migrationText='';wizardBusy=awaitingOpera=false;delete dialog.sources
 }
 $('#drawer').hidden=!panel;$('#drawer').className=panel==='menu'?'menuDrawer':['appearance','settings'].includes(panel)?'settingsDrawer':panel==='shortsSide'?'shortsPane':panel==='telegramSide'?'telegramPane':panel==='spotify'?'playerPane':panel==='aya'?'chatDrawer':panel==='extensionView'?'extPane'+(extMode==='options'?' extWide':' extBubble'):panel==='reader'?'wide':panel==='sources'?'migrateDrawer':''
 $('#drawer').classList.toggle('leftDrawer',panel==='spaces'||(railClick||panel==='telegramSide'||panel==='shortsSide')&&!on('right'))
 if(panel){
  restorePaneSize()
  if(['reader','qr'].includes(panel))dialog[panel]={}
  drawPanel(true)
  if(['extensions','sources','tasks','profiles','permissions','reader','qr'].includes(panel))post(panel)
  if(panel==='spotify')startMusic()
  if(panel==='aya')post('chatList')
   if(panel==='downloads')post('jobs')
  if(panel==='history')post('refresh')
  if(panel==='palette'||panel==='tabs')$('#filter')?.focus()
 }
 if(!panel){$('#body').replaceChildren();$('#panelHead').replaceChildren()}
 if(S.tabs){chromeUI();clock();syncWidgets()}layout()
}
function run(cmd,v=''){
 if(cmd.startsWith('doc.')){noteAction(cmd.slice(4),v);return}
 if(cmd.startsWith('music')){handleMusic(cmd,v);return}
 if(cmd==='telegram'&&railClick){
  if(panel==='telegramSide'){show();return}
  show('telegramSide');post('telegramSide');return
 }
 if(cmd==='telegram'){show();post('telegram');return}
 const val=id=>$('#'+id)?.value.trim()||''
 switch(cmd){
 case 'dismiss':dismissPanel();return
 case 'itemToggle':case 'itemUp':case 'itemDown':editItems(cmd,v);return
 case 'resetMenu':editItems('itemReset','menuItems');editItems('itemReset','menuWidgets');return
 case 'peekInbox':peekInbox(v);return
 case 'openMessages':show('telegramSide');post('telegramSide');return
 case 'toggleShortsAuto':post('pref',on('autoShorts')?'0':'1','autoShorts');return
 case 'wallSeason':gallerySeason=v;drawPanel();return
 case 'scene':if(v==='auto')gallerySeason='';post('pref',v,'wallMode');return
 case 'openExt':case 'openOptions':openExtension(v,cmd==='openOptions');return
 case 'manageExt':manageExtension(v);return
 case 'reloadSite':show();post('reload');return
 case 'toggleRail':if(panel==='menu')show();post('toggleRail');return
 case 'pip':case 'returnVideo':show();post(cmd,v);return
 case 'noDefault':post('pref','1','noDefault');return
 case 'translate':if(panel)show();post('translate',v);return
 case 'panel':if(v===panel)dismissPanel();else show(v);return
 case 'talk':quote=(quote+1)%5;face=(face+1)%5;talk();chromeUI();if(quote===2)show('aya');return
 case 'month':now=new Date(now.getFullYear(),now.getMonth()+Number(v),1);drawPanel();return
 case 'aiSearch':post('aiSearch',val('query'));hideSuggestions();return
 case 'search':if(val('query'))post('go',val('query'));return
 case 'tabMenu':target=v;show('tab');return
 case 'group':post('group',val('group'),v);show('tabs');return
 case 'addSpace':if(val('spaceName')){post('space',val('spaceName'));show()}return
 case 'quickRemove':post('delQuick',target);show();return
 case 'quickSave':post('quickEdit',val('qurl'),val('qname'),{original:target});return
 case 'addQuick':if(val('qname')&&val('qurl')){post('quickAdd',val('qurl'),val('qname'));show()}return
 case 'delTodo':D.todos.splice(+v,1);saveTodos();return
 case 'createProfile':case 'renameProfile':if(val('profileName'))post(cmd==='createProfile'?'create':'rename',val('profileName'));return
 case 'rescan':show('sources');return
 case 'cancelHandoff':post('cancelHandoff');return
 case 'migrate':{
  if(wizardBusy||awaitingOpera||!$('#source'))return
  const config=selection()
  if(!Object.values(config).some(Boolean))return
  wizardBusy=true;enableWizard()
  $('#fileResult').textContent='';fileStatus=''
  $('#handoff').hidden=true
  post('migrate',$('#source').value,'',config);return
 }
 case 'generate':$('#generated').value=generate();return
 case 'copyPass':post('copy',val('generated'));return
 case 'bind':if(/^(Ctrl|Alt)\+/.test(val('keys')))post('pref',val('binding'),'key.'+val('keys'));return
 case 'unbind':post('pref','',v);return
 case 'ask':sendChat();return
 case 'chatNew':case 'chatDelete':case 'chatSettings':case 'renameChat':case 'saveChatName':
 case 'cancelChatName':case 'suggestChat':case 'retryChat':chatCommand(cmd,v);return
 case 'unsplit':post('split',A.id);show();return
 case 'detach':case 'batch':case 'new':case 'home':case 'open':case 'go':case 'select':case 'split':case 'space':case 'duplicate':case 'undo':case 'full':case 'shot':case 'pdf':case 'print':case 'moveSpace':show();break
 }
 post(cmd,v)
}
document.addEventListener('click',e=>{
 const el=e.target.closest('[data-cmd],[data-panel]')
 if(!el)return
 railClick=!!el.closest('#rail')
 queueMicrotask(()=>railClick=false)
 if(el.dataset.panel)run('panel',el.dataset.panel)
 else run(el.dataset.cmd,el.dataset.v)
})
document.addEventListener('contextmenu',e=>{
 if(panel==='shortsSide'&&e.target.closest('#rail [data-panel=shortsSide],.shortsControls')){
  e.preventDefault();post('shortsTab');return
 }
 const ext=e.target.closest('.extBtn')
 if(ext){e.preventDefault();manageExtension(ext.dataset.v);return}
 let tab=e.target.closest('.tab')
 if(tab){e.preventDefault();run('tabMenu',tab.dataset.id)}
 const link=e.target.closest('.link')
 if(link){e.preventDefault();target=link.dataset.v;show(target?'quickEdit':'quick');$('#qname')?.select()}
})
document.addEventListener('auxclick',e=>{
 if(e.button!==1)return
 const tab=e.target.closest('.tab')
 if(tab){e.preventDefault();post('close',tab.dataset.id);return}
 const link=e.target.closest('[data-cmd=go],[data-cmd=open],[data-cmd=new]')
 if(link){e.preventDefault();post('background',link.dataset.v||'')}
})
$('#horizontal').onwheel=e=>$('#horizontal').scrollLeft+=e.deltaY
function saveTodos(){post('todo',D.todos);home();if(panel==='notes')drawPanel()}
document.addEventListener('change',e=>{
 const el=e.target
 if(el.id==='source'){
  fileStatus=migrationText='';$('#fileResult').textContent=$('#migrationResult').textContent=''
  $('#progress').hidden=$('#handoff').hidden=true;scanExports()
 }
 if(el.classList.contains('exportChoice'))$('#'+el.id.replace('File','')).checked=!!el.value
 if(el.closest('.wizard'))enableWizard()
 if(el.dataset.pref){post('pref',el.type==='checkbox'?+el.checked:el.value,el.dataset.pref)}
 if(el.dataset.task){D.todos[+el.dataset.task].done=el.checked;saveTodos()}
})
let searchBox=null, searchRows=[], searchIndex=-1, searchSeq=0, searchTimer, typed='',localRows=[]
const searchPopup=$('#suggestList'), searchSpace=$('#suggestSpace')
function hideSuggestions(){
 if(!searchBox&&searchPopup.hidden)return
 searchSeq++
 clearTimeout(searchTimer)
 if(searchBox){searchBox.setAttribute('aria-expanded','false');searchBox.removeAttribute('aria-activedescendant')}
 searchBox=null;searchIndex=-1;searchRows=[];typed='';localRows=[]
 searchPopup.hidden=searchSpace.hidden=true
 searchPopup.innerHTML=''
 post('cancelSuggest')
 layout()
}
function placeSuggestions(){
 if(searchPopup.hidden||!searchBox)return
 const ref=(searchBox.id==='url'?$('#omnibox'):searchBox.closest('.search')).getBoundingClientRect()
 const width=Math.min(Math.max(320,ref.width),innerWidth-24)
 const below=innerHeight-ref.bottom, above=ref.top
 const up=searchBox.id==='query'&&below<220&&above>below
 Object.assign(searchPopup.style,{width:width+'px',left:Math.max(12,Math.min(ref.left,innerWidth-width-12))+'px',
  maxHeight:Math.max(92,Math.min(410,(up?above:below)-22))+'px',bottom:up?(innerHeight-ref.top+7)+'px':'auto',top:up?'auto':(ref.bottom+7)+'px'})
 const live=searchBox.id==='url'&&!!(A.url||S.split)
 searchSpace.hidden=!live
 if(live)searchSpace.style.height=searchPopup.offsetHeight+12+'px'
 layout()
}
function suggestLabel(row){
 const prefix=typed.trimStart()
 if(row.cmd!=='searchText'||!row.label.toLocaleLowerCase().startsWith(prefix.toLocaleLowerCase()))return esc(row.label)
 return esc(row.label.slice(0,prefix.length))+'<strong>'+esc(row.label.slice(prefix.length))+'</strong>'
}
function paintSuggestions(){
 const el=searchBox
 if(!el)return
 searchPopup.innerHTML=searchRows.map((x,i)=>`<button id="sug-${i}" role="option" aria-selected="${i===searchIndex}" tabindex="-1" data-pick="${i}">
  ${ico(x.icon)}<span class="grow cut">${suggestLabel(x)}</span><small class="cut">${esc(x.hint)}</small>${ico('arrow-right')}</button>`).join('')
 el.setAttribute('role','combobox');el.setAttribute('aria-autocomplete','list');el.setAttribute('aria-controls','suggestList')
 el.setAttribute('aria-expanded','true')
 if(searchIndex>=0)el.setAttribute('aria-activedescendant','sug-'+searchIndex)
 else el.removeAttribute('aria-activedescendant')
 searchPopup.hidden=false;placeSuggestions()
 if(searchIndex>=0)$('#sug-'+searchIndex)?.scrollIntoView({block:'nearest'})
}
function pastQueries(input){
 if(S.guest||on('noHistory')||!on('rememberSearch',true))return []
 return (D.searches||[]).filter(x=>x.toLowerCase().includes(input.toLowerCase())).slice(0,input?3:7).map(value=>({value,label:value,cmd:'searchText',icon:'rotate-ccw-clock',hint:t('Мой запрос','Recent search')}))
}
document.addEventListener('click',e=>{if(['query','url'].includes(e.target.id)&&!e.target.value)startSuggest(e.target,false)})
function localMatches(input){
 const q=input.toLocaleLowerCase(), links=[], seen=new Set()
 for(const [items,icon] of [[D.marks,'bookmark'],[D.quick,'layout-dashboard'],[D.history,'rotate-ccw-clock']]){
  for(const x of items||[]){
   if(!x.url||seen.has(x.url)||!(x.title+' '+x.url).toLocaleLowerCase().includes(q))continue
   let host
   try{const u=new URL(x.url);if(!['http:','https:'].includes(u.protocol))continue;host=u.hostname}catch{continue}
   links.push({icon,label:x.title||host,hint:host,value:x.url,cmd:'go'})
   seen.add(x.url)
   if(links.length>=4)return links
  }
 }
 return links
}
function startSuggest(el,online){
 if(!on('suggest',true)||(!el.value.trim()&&!pastQueries('').length)||el.value.length>180){hideSuggestions();return}
 clearTimeout(searchTimer);post('cancelSuggest')
 const seq=String(++searchSeq)
 searchBox=el;typed=el.value;searchIndex=-1;searchPopup.scrollTop=0
 const text=typed.trimStart()
 localRows=pastQueries(text.trimEnd()).concat(text?localMatches(text.trimEnd()):[])
 searchRows=!text?localRows:[{icon:'search',label:text,hint:t('Поиск или переход','Search or open'),value:text,cmd:'go'},...localRows]
 paintSuggestions()
 if(online&&on('onlineSuggest',true)&&!S.guest&&text.length>=1){
  searchTimer=setTimeout(()=>{if(String(searchSeq)===seq&&document.activeElement===el)post('suggest',text,seq)},170)
 }
}
function receiveSuggestions(msg){
 if(!searchBox||msg.revision!==String(searchSeq)||msg.text!==typed.trimStart()||document.activeElement!==searchBox||searchIndex>=0)return
 const list=msg.items.filter(x=>x.toLowerCase()!==msg.text.trimEnd().toLowerCase()).slice(0,10).map((x,i)=>({
  icon:'search',label:x,hint:i===0?msg.provider||'':'',value:x,cmd:'searchText'
 }))
 if(!list.length)return
 searchRows=[...list,...localRows.filter(row=>!list.some(x=>x.value.toLowerCase()===row.value.toLowerCase()))]
 searchPopup.scrollTop=0
 paintSuggestions()
}
function pickSuggestion(index){
 const row=searchRows[index],el=searchBox
 if(!el||!row)return
 hideSuggestions();el.blur()
 if(el.id==='query')el.value=''
 show();post(row.cmd,row.value)
}
function suggestKey(e){
 if(!searchBox||e.target!==searchBox||e.isComposing)return false
 if(e.key==='Escape'){e.preventDefault();searchBox.value=typed;hideSuggestions();return true}
 if(e.key==='Enter'&&searchIndex!==-1){e.preventDefault();pickSuggestion(searchIndex);return true}
 if(!['ArrowDown','ArrowUp'].includes(e.key))return false
 e.preventDefault()
 searchIndex+=e.key==='ArrowDown'?1:-1
 if(searchIndex===searchRows.length)searchIndex=-1
 if(searchIndex===-2)searchIndex=searchRows.length-1
 searchBox.value=searchRows[searchIndex]?.value??typed;paintSuggestions()
 return true
}
searchPopup.addEventListener('mousedown',e=>e.preventDefault())
searchPopup.addEventListener('click',e=>{const b=e.target.closest('[data-pick]');if(b)pickSuggestion(+b.dataset.pick)})
document.addEventListener('focusout',e=>{if(e.target===searchBox)hideSuggestions()})
document.addEventListener('compositionend',e=>{if(['query','url'].includes(e.target.id))startSuggest(e.target,true)})
window.addEventListener('resize',placeSuggestions)
$('#home').addEventListener('scroll',()=>{if(searchBox?.id==='query')placeSuggestions()})
document.addEventListener('input',e=>{
 const el=e.target
 if(el.id==='query'||el.id==='url'){
  if(!e.isComposing)startSuggest(el,!['insertFromPaste','insertFromDrop'].includes(e.inputType))
  return
 }
 if(el.classList.contains('note')){
  D.note=el.value;post('note',el.value);if(!noteId&&$('#mdText'))$('#mdText').value=D.note
  document.querySelectorAll('.note').forEach(n=>{if(n!==el)n.value=D.note})
 }
 if(el.id==='filter'){
  let q=el.value.toLowerCase()
  document.querySelectorAll('#body [data-filter],#commands button').forEach(n=>n.hidden=!(n.dataset.filter||n.innerText).toLowerCase().includes(q))
 }
})
let languageInput=null
function rememberLanguage(e){
 if(!((e.key==='Alt'&&e.shiftKey)||(e.key==='Shift'&&e.altKey)))return
 const el=document.activeElement
 if(el?.matches('input:not([type=checkbox]),textarea'))languageInput={el,until:performance.now()+800}
}
document.addEventListener('keydown',rememberLanguage,true)
document.addEventListener('pointerdown',()=>languageInput=null,true)
$('#url').onfocus=e=>{if(languageInput?.el!==e.target||performance.now()>languageInput.until)e.target.select()}
$('#url').onblur=e=>{
 const el=e.target
 if(languageInput?.el===el&&performance.now()<languageInput.until){
  setTimeout(()=>{if(document.activeElement!==el)el.value=A.url||''},850)
  return
 }
 el.value=A.url||''
}
document.addEventListener('keyup',e=>{
 if(!languageInput||!['Alt','Shift'].includes(e.key))return
 const {el,until}=languageInput
 if(el.isConnected&&performance.now()<until&&document.hasFocus()&&document.activeElement===document.body)el.focus({preventScroll:true})
 if(!e.altKey&&!e.shiftKey)languageInput=null
})
document.addEventListener('keydown',e=>{
 if(e.isComposing||suggestKey(e))return
 const el=e.target
 if(el.id==='keys'&&(e.altKey||e.ctrlKey)&&!['Alt','Shift','Control'].includes(e.key)){
  e.preventDefault()
  if(/^(Key[A-Z]|Digit\d)$/.test(e.code))el.value=(e.ctrlKey?'Ctrl+':'')+(e.altKey?'Alt+':'')+(e.shiftKey?'Shift+':'')+e.code.replace('Key','').replace('Digit','D')
  return
 }
 if(e.key==='Escape'){if(panel==='shortsSide'&&sideComments){post('closeComments');return}dismissPanel();$('#url').blur()}
 if(e.key!=='Enter')return
 if(el.id==='url'||el.id==='query'){
  const input=el.value;el.blur();if(el.id==='query')el.value=''
  if(input.trim())run('go',input)
 }else if(el.classList.contains('newTodo')&&el.value.trim()){
  D.todos.push({text:el.value.trim(),done:false});saveTodos()
  $(panel==='notes'?'#body .newTodo':'#home .newTodo')?.focus()
 }else if(el.id==='filter')$('#commands button:not([hidden]),#body [data-filter]:not([hidden]) .row')?.click()
})
chrome.webview.addEventListener('message',e=>{
 const msg=e.data
 switch(msg.kind){
 case 'quickSaved':if(panel==='quickEdit')show();break
 case 'docDeleted':if(noteId===msg.id)noteId='';if(panel==='notes')drawPanel();break
 case 'comments':if(panel==='shortsSide'){sideComments=msg.open;layout()}break
 case 'closeSide':if(panel==='telegramSide'||panel==='shortsSide')show();break
 case 'state':{
  const prev=g('lang'),oldHost=S.siteHost,oldFailure=S.shortSideFailed
  if(S.active!==msg.active||A.url!==msg.tabs.find(o=>o.id===msg.active)?.url)hideInbox()
  S=msg
  if(msg.info){
   if(msg.info.history==null)msg.info.history=D.history
   if(msg.info.marks==null)msg.info.marks=D.marks
   D=msg.info
  }
  A=S.tabs.find(o=>o.id===S.active)
  if(panel==='shortsSide'){
   if(oldFailure!==S.shortSideFailed)drawPanel()
   const check=$('#body [data-pref=autoShorts]');if(check)check.checked=on('autoShorts')
  }
  if(panel==='aya')provider()
  render()
  if(panel==='privacy'){
   if(S.siteHost!==oldHost)drawPanel()
   else if($('#pageBlocked'))$('#pageBlocked').textContent=S.adCount
  }
  const editingLink=panel==='quick'&&($('#qname')?.value||$('#qurl')?.value!==A.url)
  if(panel&&(prev!==g('lang')||(!editingLink&&['controls','appearance','settings','privacy','password','keys','extensions','tabs','tab','spaces','marks','history','closed','quick','split'].includes(panel)&&msg.info&&!$('#filter')?.value&&(!document.activeElement?.dataset?.pref||document.activeElement.type==='checkbox'||document.activeElement.tagName==='SELECT'))))drawPanel()
  break
 }
 case 'adCount':
  S.blocked=msg.total
  if($('#totalBlocked'))$('#totalBlocked').textContent=msg.total
  if(S.active===msg.page){
   S.adCount=msg.count
   if($('#pageBlocked'))$('#pageBlocked').textContent=msg.count
   const shield=$('#tools .shieldBtn')
   if(shield){shield.outerHTML=shieldButton();$('#tools')._html=null}
  }
  break
 case 'extensionSize':
  if(panel==='extensionView'&&extMode==='popup'&&msg.id===extId){
   const el=$('#drawer')
   el.style.setProperty('--popup-w',msg.width+2+'px')
   el.style.setProperty('--popup-h',msg.height+2+'px')
   layout()
  }
  break
 case 'extensionReady':if(panel==='extensionView'&&msg.id===extId){extReady=true;$('#body').replaceChildren();layout()}break
 case 'extensions':
  dialog.extensions=msg.items||[]
  if(S.tabs)chromeUI()
  if(panel==='extensions')drawPanel()
  if(panel==='extensionView'){
   if(!dialog.extensions.some(o=>o.id===extId&&o.isEnabled))show('extensions')
   else{extHeader();layout()}
  }
  break
 case 'suggestions':receiveSuggestions(msg);break
 case 'updateProgress':
  if(S.checking){S.updatePercent=msg.percent;if($('#releaseCard'))update('#releaseCard',releaseBox())}
  break
 case 'size':S.max=msg.max;if(S.tabs)chromeUI();break
 case 'panel':if(msg.panel==='telegramQuick')run('telegram');else show(msg.panel);break
 case 'focus':$('#url').focus();$('#url').select();break
 case 'shotSaved':shotSaved(msg);break
 case 'ratio':S.splitRatio=msg.percent;splitStyle(msg.percent);break
 case 'inboxPreview':inboxPreview(msg);break
 case 'inbox':if(inbox.count!==msg.count)hideInbox();inbox=msg;syncWidgets();break
 case 'player':player=msg;paintMusic();break
 case 'expandMusic':if(panel!=='spotify')show('spotify');expandMusic(true);break
 case 'savedPlaylist':if($('#musicForm')){$('#musicForm').hidden=true;$('#playlistUrl').value='';$('#playlistTitle').value=''}break
 case 'toast':toast(msg.text,msg.mood);break
 case 'sources':dialog.sources=msg.items||[];if(panel==='sources'){drawPanel();scanExports()}break
 case 'exports':renderChoices(msg);break
 case 'handoff':{
  if(panel!=='sources')break
  awaitingOpera=msg.waiting
  const box=$('#handoff')
  box.hidden=!msg.text
  box.innerHTML=msg.text?`<span>${esc(msg.text)}</span>${msg.waiting?btn(t('Отменить ожидание','Stop waiting'),'cancelHandoff','','soft'):''}`:''
  if(msg.waiting&&$('#migrationResult')?.textContent.includes(t('Подключаю Opera GX','Connecting to Opera GX')))$('#migrationResult').textContent=''
  enableWizard()
  if(msg.text)box.scrollIntoView({block:'nearest'})
  break
 }
 case 'fileResult':
  fileStatus=msg.text;S.hasVault=msg.hasVault;chromeUI()
  if($('#fileResult')){$('#fileResult').textContent=fileStatus;$('#fileResult').scrollIntoView({block:'nearest'})}
  break
 case 'progress':
  wizardBusy=msg.busy;migrationText=msg.text
  if($('#progress')){
   $('#progress').hidden=!msg.busy
   $('#progress').value=msg.value
   $('#migrationResult').textContent=msg.text
   $('#migrationResult').style.color=msg.failed?'var(--a)':'var(--text)'
   enableWizard()
   if(!msg.busy)$('#migrationResult').scrollIntoView({block:'nearest'})
  }
  break
 case 'volume':if($('#miniSound'))$('#miniSound').value=msg.level;break
 case 'picture':clipPhoto=msg.url;show('picture');break
 case 'outside':if(panel)show();hideSuggestions();hideInbox();break
 case 'paste':clip=msg.text;if($('#clip'))$('#clip').innerText=clip;break
 case 'chats':receiveChats(msg);break
 default:dialog[msg.kind]=msg.items||msg;if(panel===msg.kind)drawPanel()
 }
})
post('ready')
