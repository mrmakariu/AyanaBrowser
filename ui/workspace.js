'use strict'
const shortsIcon=()=>'<svg viewBox="0 0 24 24" aria-hidden="true"><path fill="#ff214c" d="M17.4 1.4a4.55 4.55 0 0 1 4.08 8.13l-2.85 1.42a4.56 4.56 0 0 1 .12 8.21L7.2 24A4.55 4.55 0 0 1 3 15.92l2.54-1.3a4.55 4.55 0 0 1-.2-8.14Z" transform="translate(0 -.5) scale(.98)"/><path fill="white" d="M9.6 8.2v7.6l6.6-3.8Z"/></svg>'
const shortsLabel=()=>t('Автолистание Shorts','Auto-scroll Shorts')
function autoShortsButton(){
 const active=on('autoShorts'),title=shortsLabel()+' · '+(active?t('Включено','On'):t('Выключено','Off'))
 return `<button class="ico ${active?'sel':''}" data-cmd="toggleShortsAuto" title="${title}" aria-label="${shortsLabel()}" aria-pressed="${active}"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="m6 11 6 5 6-5M6 17l6 5 6-5"/><path d="M9 1v8l7-4z" fill="currentColor" stroke="none"/></svg></button>`
}
function shortsPanel(){
 const note=S.shortSideFailed?t('Не удалось открыть Shorts. Обновите ленту или откройте её во вкладке.','Could not load Shorts. Try reloading or opening in a tab.'):t('Открываю Shorts…','Opening Shorts…')
 const arrow=(direction,label)=>`<button class="ico" data-cmd="stepShorts" data-v="${direction}" aria-label="${label}" title="${label}"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="${direction==='up'?'m5 15 7-7 7 7':'m5 9 7 7 7-7'}"/></svg></button>`
 return `<div id="shortsSpace"><p>${note}</p></div><div class="shortsControls">${toggle('autoShorts',shortsLabel())}${arrow('up',t('Предыдущий ролик','Previous Short'))}${arrow('down',t('Следующий ролик','Next Short'))}</div>`
}
function quickApps(){
 return (on('telegramBtn',true)?`<button data-cmd="telegram" class="${panel==='telegramSide'?'sel':''}" aria-label="Telegram Web" title="Telegram Web">${logo({url:'https://telegram.org'})}</button>`:'')+
  (on('spotifyBtn',true)?`<button data-panel="spotify" class="${panel==='spotify'?'sel':''}" aria-label="Spotify Web" title="Spotify Web">${logo({url:'https://spotify.com'})}</button>`:'')+
  (on('shortsBtn',true)?`<button data-panel="shortsSide" class="${panel==='shortsSide'?'sel':''}" aria-label="YouTube Shorts" title="YouTube Shorts">${shortsIcon()}</button>`:'')
}
function splitOptions(){
 return toggle('splitBar',t('Строка адресов над страницами','Split address strip'),true)+
  `<div class="ratioTools">${[33,50,67].map(n=>btn(n+' / '+(100-n),'splitRatio',n,'soft')).join('')}</div>`+
  p(t('Потяните разделитель мышью. Двойной щелчок вернёт равную ширину.','Drag the divider. Double-click to restore equal widths.'))
}
function splitStyle(n){
 const left=Math.round(Math.min(85,Math.max(15,n||50)))
 $('#stage').style.setProperty('--divide','calc('+left+'% - '+(9*left/100)+'px)')
}
function workspaceOptions(){
 return h(t('Звук вкладок','Tab sounds'))+
  toggle('tabSound',t('Звуки вкладок','Enable tab sounds'),true)+
  (on('tabSound',true)?toggle('soundOpen',t('Открытие вкладки','Opening a tab'),true)+toggle('soundClose',t('Закрытие вкладки','Closing a tab'),true):'')+
  h(t('Боковая панель и загрузки','Sidebar and downloads'))+
  toggle('spotifyBtn','Spotify Web',true)+toggle('telegramBtn','Telegram Web',true)+toggle('shortsBtn','YouTube Shorts',true)+
  toggle('autoShorts',shortsLabel())+
  toggle('backgroundMusic',t('Оставлять играющий Spotify Web в фоне при закрытии вкладки','Keep Spotify Web playing after tab close'),true)+
  toggle('showDownloads',t('Открывать панель при скачивании','Show panel when downloading'),true)+
  toggle('shotBtn',t('Кнопка снимка всей страницы','Full page screenshot button'),true)+
  h(t('Разделение экрана','Split view'))+splitOptions()+h('Telegram Web')+
  (S.guest?p(t('В гостевом окне уведомления отключены.','Guest notifications are disabled.')):
   toggle('backgroundTelegram',t('Оставлять Telegram Web в фоне без вкладки','Keep Telegram Web running without a tab'),true)+
   toggle('telegramAlerts',t('Уведомления на рабочем столе','Desktop notifications'),true)+
   (on('telegramAlerts',true)?toggle('telegramText',t('Показывать имя и текст','Include name and text'),true)+
    toggle('telegramSound',t('Дополнительный звук Windows','Extra Windows sound')):'')+
   p(t('Откройте Telegram Web и разрешите уведомления. В фоновом режиме они приходят даже после закрытия панели или вкладки, пока браузер открыт.','Open Telegram Web and allow notifications. In background mode, notifications continue after closing the panel or tab while the browser is running.'))+pr('permissions'))
}
let player={},musicOpen=false,musicTimer=0
function musicPanel(){
 return `<section class="songBox">
  <div class="line"><strong>${logo({url:'https://spotify.com'})} Spotify</strong><small class="grow">WEB PLAYER</small><button class="ico" data-cmd="musicRetry" title="${t('Перезагрузить','Reload')}">${ico('rotate-cw')}</button></div>
  <div class="track"><div id="artwork" aria-hidden="true"><i></i></div><div id="song"></div></div><div class="transport"></div></section>
  <div class="line playerTools"><button class="soft grow" data-cmd="musicExpand"></button>
   ${b('x','musicOff',t('Остановить и выгрузить плеер','Stop and unload player'))}</div>
  <div id="musicHost" hidden></div><div id="musicSpace" hidden></div>
  <section id="playlistBox">
   <div id="musicHelp"></div>
   <div class="line"><h3 class="grow">${t('Мои плейлисты','My playlists')}</h3>${b('plus','musicAdd',t('Закрепить плейлист','Pin playlist'))}</div>
   <div id="musicForm" hidden>
    ${field('playlistTitle',t('Название','Title'))+field('playlistUrl','https://open.spotify.com/playlist/…')+btn(t('Закрепить','Pin'),'musicSave')}
   </div>
   <div id="pinned"></div><div id="discover"></div>
  </section>`
}
function musicCommand(key,value='',label=''){post('music',value,key,{label})}
function paintCover(sources){
 const slot=$('#artwork'),key=JSON.stringify(sources)
 if(!slot||slot.dataset.sources===key)return
 slot.dataset.sources=key
 slot.querySelector('img')?.remove()
 const img=new Image()
 img.alt=''
 img.referrerPolicy='no-referrer'
 img.decoding='async'
 let i=0
 function next(){
  if(!slot.isConnected||slot.dataset.sources!==key||i>=sources.length)return
  img.src=sources[i++]
 }
 img.onerror=next
 img.onload=()=>{if(slot.isConnected&&slot.dataset.sources===key)slot.append(img)}
 next()
}
function paintMusic(){
 if(panel!=='spotify'||!$('#song'))return
 const x=player
 paintCover(x.covers||[])
 const title=x.title||(x.busy?t('Загрузка…','Loading…'):t('Выберите музыку','Choose music'))
 update('#song',`<strong class="cut" title="${esc(title)}">${esc(title)}</strong><span class="cut">${esc(x.artist||(x.playing?t('Сейчас играет','Now playing'):'Spotify Web'))}</span>`)
 const skip=(next)=>`<button class="ico skip" data-cmd="musicStep" data-v="${next?'next':'previous'}" title="${next?t('Следующий трек','Next track'):t('Предыдущий трек','Previous track')}"><svg viewBox="0 0 24 24" fill="currentColor"><path transform="${next?'':'translate(24 0) scale(-1 1)'}" d="M5 5 16 12 5 19z M17 5h2v14h-2z"/></svg></button>`
 update('.transport',skip(false)+b(x.playing?'pause':'play','musicStep',x.playing?t('Пауза','Pause'):t('Воспроизвести','Play'),'toggle','bigPlay')+skip(true))
 update('[data-cmd=musicExpand]',musicOpen?t('Свернуть до пульта','Compact controls'):t('Открыть Spotify Web','Open Spotify Web'))
 $('#musicHost').hidden=$('#musicSpace').hidden=!musicOpen
 $('#playlistBox').hidden=musicOpen
 $('#musicHost').textContent=x.hint|| (x.failed?t('Ошибка загрузки. Нажмите ↻ для повтора.','Could not load. Press ↻ to retry.'):x.host||'open.spotify.com')
 const help=x.hint||(x.failed?t('Не удалось загрузить Spotify Web. Проверьте соединение и нажмите ↻.','Could not load Spotify Web. Check the connection and retry.'):!x.loaded?t('Плеер загружается по запросу.','Player loads on demand.'):!x.ready&&!x.playing?t('Откройте Spotify Web, войдите и запустите трек. Затем сверните плеер.','Open Spotify Web, sign in, play a track, then collapse the player.'):t('Закрытие панели не прерывает музыку.','Music continues when you close the panel.'))
 update('#musicHelp',p(help))
 const saved=x.pinned||[],discovered=(x.lists||[]).filter(y=>!saved.some(s=>s.url===y.url))
 const item=(y,pinned)=>`<div class="line listTrack">${row('play',y.title,'musicPlaylist',y.url)}${pinned?b('x','musicRemove',t('Открепить','Unpin'),y.url):b('plus','musicPin',t('Закрепить','Pin'),y.url)}</div>`
 update('#pinned',saved.map(y=>item(y,true)).join('')||p(t('Добавьте плейлист по ссылке через «+».','Use + to pin a playlist by URL.')))
 update('#discover',discovered.length?h(t('Из веб-плеера','From the web player'))+discovered.map(y=>item(y,false)).join(''):'')
}
function expandMusic(expand){
 musicOpen=expand
 if(panel!=='spotify')return
 $('#drawer').classList.toggle('musicWide',expand)
 restorePaneSize()
 paintMusic();layout()
}
function startMusic(){
 musicOpen=false;paintMusic()
 musicCommand('open')
 clearInterval(musicTimer)
 musicTimer=setInterval(()=>{if(!document.hidden&&panel==='spotify')musicCommand('poll')},1700)
}
function handleMusic(cmd,v){
 switch(cmd){
 case 'musicExpand':if(!player.loaded)musicCommand('open');expandMusic(!musicOpen);break
 case 'musicRetry':musicCommand('retry');break
 case 'musicOff':musicCommand('off');player={};show();break
 case 'musicAdd':$('#musicForm').hidden=!$('#musicForm').hidden;if(!$('#musicForm').hidden)$('#playlistUrl').focus();break
 case 'musicSave':musicCommand('save',$('#playlistUrl').value.trim(),$('#playlistTitle').value.trim());break
 case 'musicPin':musicCommand('save',v,player.lists?.find(y=>y.url===v)?.title||'');break
 case 'musicRemove':musicCommand('remove',v);break
 case 'musicStep':musicCommand(v);break
 case 'musicPlaylist':musicCommand('playlist',v);break
 }
}
function shotSaved(msg){
 toast(t('Снимок в «Изображения / AyanaBrowser»','Saved to Pictures / AyanaBrowser')+(msg.scaled?t(' · уменьшен',' · scaled'):''),1)
 $('#toast').insertAdjacentHTML('beforeend',b('folder','showShot',t('Показать в папке','Show in folder')))
}
