// Runs in each site document. The button holds only a reference to its own video.
(()=>{
 'use strict'
 const slot=Symbol.for('ayana.player.v1')
 if(window[slot]||!/^https?:$/.test(location.protocol))return
 const en=__AYANA_EN__
 const action='https://ayana.invalid/video-popout'
 const videos=document.getElementsByTagName('video')
 let target=null,host=null,button=null,label=null,fade=0,frame=0,x=0,y=0
 let candidate=null,result='',attempt=0
 const current=()=>document.pictureInPictureElement
 const ready=v=>v.isConnected&&v.readyState>=1&&v.videoWidth>0&&v.videoHeight>0
 const usable=v=>ready(v)&&!v.disablePictureInPicture&&!!document.pictureInPictureEnabled&&typeof v.requestPictureInPicture==='function'
 const area=r=>Math.max(0,Math.min(innerWidth,r.right)-Math.max(0,r.left))*Math.max(0,Math.min(innerHeight,r.bottom)-Math.max(0,r.top))
 function probe(){
  candidate=null
  if(current())return 250000000
  let best=0
  for(const v of videos){
   if(!usable(v))continue
   const r=v.getBoundingClientRect()
   if(r.width<2||r.height<2||getComputedStyle(v).visibility==='hidden')continue
   const visible=area(r)
   const score=1+Math.min(9000000,Math.round(visible))+(visible>0?10000000:0)+
      (!v.paused&&!v.ended?50000000:0)+(!v.muted&&v.volume>0?1000000:0)
   if(score>best){candidate=v;best=score}
  }
  if(best)return best
  if([...videos].some(v=>ready(v)&&!usable(v)))return -2
  return videos.length?-1:0
 }
 function run(leave,clicked=false){
  const v=candidate
  candidate=null
  const serial=++attempt
  result='pending'
  const finish=status=>{
   if(serial!==attempt)return
   result=status
   if(status==='gesture'&&v){
    const r=v.getBoundingClientRect()
    x=Math.max(0,r.left)+Math.min(r.width,innerWidth)/2
    y=Math.max(0,r.top)+Math.min(r.height,innerHeight)/2
    update()
    if(target===v){clearTimeout(fade);fade=setTimeout(hide,6500)}
   }
   if(clicked&&v?.isConnected)window.open(action,'_blank')
  }
  try{
   if(current())document.exitPictureInPicture().then(()=>finish('off'),()=>finish('failed'))
   else if(leave)finish('off')
   else if(!v||!ready(v))finish('waiting')
   else if(!usable(v))finish('blocked')
   else v.requestPictureInPicture().then(()=>finish(current()?'on':'off'),err=>
     finish(err.name==='NotAllowedError'?'gesture':['NotSupportedError','SecurityError'].includes(err.name)?'blocked':'failed'))
  }catch{finish('failed')}
  return result
 }
 const feedPage=()=>window===top&&location.protocol==='https:'&&!location.port&&/^(www\.|m\.)?youtube\.com$/.test(location.hostname)&&/^\/shorts(?:\/|$)/.test(location.pathname)
 const isFeed=()=>feedPage()&&/^\/shorts\/[^/]+/.test(location.pathname)
 let feedStyle=null,lastStep=-Infinity
 // A Short can either end normally or loop without firing "ended".
 // Watch only the visible site's main player, with no background timer.
 let autoEnabled=false,nearEnd=null,pendingNext=0,lastInput=-Infinity
 function resetAuto(){
  clearTimeout(pendingNext);pendingNext=0;nearEnd=null
 }
 function manualInput(){
  lastInput=performance.now();resetAuto()
 }
 function currentShort(video){
  if(compact&&video!==compact.video)return false
  if(!isFeed()||document.hidden||!video.isConnected||!video.videoWidth||
     !Number.isFinite(video.duration)||video.duration<=0||video.closest('.ad-showing,.ad-interrupting,ytd-ad-slot-renderer'))return false
  const reel=video.closest('ytd-reel-video-renderer,ytm-reel-item-renderer')
  if(reel){
   const active=document.querySelector('ytd-reel-video-renderer[is-active],ytm-reel-item-renderer[active]')
   if(active&&active!==reel)return false
  }
  const rect=video.getBoundingClientRect()
  return area(rect)>Math.min(rect.width*rect.height,innerWidth*innerHeight)*.45&&getComputedStyle(video).visibility==='visible'
 }
 function playback(event){
  const v=event.target
  if(threadOpen&&threadPanel?.contains(document.activeElement))return
  if(!autoEnabled||!(v instanceof HTMLVideoElement)||document.hidden||!isFeed()||pendingNext)return
  const at=v.currentTime,d=v.duration
  const url=location.pathname
  if(event.type!=='ended'){
   if(!Number.isFinite(d)||!d||v.paused)return
   if(event.type==='timeupdate'&&!v.seeking&&at>=d-Math.min(d*.45,Math.max(.7,v.playbackRate*.55))){
    if(currentShort(v))nearEnd={v,url,at,source:v.currentSrc,d}
    return
   }
   if(nearEnd?.v!==v)return
   const prior=nearEnd
   nearEnd=null
   if(prior.url!==url||v.currentSrc!==prior.source||Math.abs(prior.d-d)>.25||
      at>Math.min(.65,d*.4)||at>=prior.at||performance.now()-lastInput<550)return
  }
  if(!currentShort(v))return
  nearEnd=null
  const source=v.currentSrc
  pendingNext=setTimeout(()=>{
   pendingNext=0
   if(!autoEnabled||location.pathname!==url||v.currentSrc!==source||!currentShort(v)||v.paused&&!v.ended)return
   step(1,true)
  },100)
 }
 function autoShorts(enabled){
  const next=!!enabled&&isFeed()
  if(next===autoEnabled)return
  autoEnabled=next;resetAuto()
  const listen=next?'addEventListener':'removeEventListener'
  for(const name of ['timeupdate','seeking','ended'])document[listen](name,playback,true)
  for(const name of ['pointerdown','keydown','wheel'])window[listen](name,manualInput,{capture:true,passive:true})
  for(const name of ['visibilitychange','yt-navigate-start'])document[listen](name,resetAuto,true)
  window[listen]('pagehide',resetAuto,true)
 }
 function step(delta,automatic=false){
  if(!(feedStyle||automatic&&autoEnabled)||!isFeed()||performance.now()-lastStep<300)return false
  resetAuto()
  lastStep=performance.now()
  const direction=delta<0?'up':'down'
  const controls=document.querySelectorAll('#navigation-button-'+direction+' button,button#navigation-button-'+direction+',#navigation-button-'+direction+' [role=button]')
  for(const control of controls){
   if(!control.disabled&&control.getAttribute('aria-disabled')!=='true'){
    control.click()
    return true
   }
  }
  const clips=[...document.querySelectorAll('ytd-reel-video-renderer,ytm-reel-item-renderer')]
  const active=clips.find(c=>c.hasAttribute('is-active')||c.hasAttribute('active'))||
    clips.sort((a,b)=>area(b.getBoundingClientRect())-area(a.getBoundingClientRect()))[0]
  if(active){
   const next=delta<0?active.previousElementSibling:active.nextElementSibling
   if(next?.matches('ytd-reel-video-renderer,ytm-reel-item-renderer')){
    next.scrollIntoView({block:'center',behavior:'smooth'});return true
   }
  }
  const strip=document.querySelector('ytd-shorts #shorts-container,ytm-shorts #shorts-container,#shorts-container')
  if(!strip)return false
  strip.scrollBy({top:Math.sign(delta)*strip.clientHeight,behavior:'smooth'})
  return true
 }
 function wheel(e){
  if(!isFeed()||!feedStyle||e.ctrlKey||!e.deltaY||e.target.closest?.('input,textarea,[contenteditable=true],[role=dialog],ytd-engagement-panel-section-list-renderer'))return
  if(performance.now()-lastStep<300||step(e.deltaY)){e.preventDefault();e.stopImmediatePropagation()}
 }
 function arrows(e){
  if(!feedStyle||!isFeed()||e.altKey||e.ctrlKey||e.metaKey||!['ArrowDown','ArrowUp'].includes(e.key)||
    e.target.closest?.('input,textarea,[contenteditable=true],[role=dialog],ytd-engagement-panel-section-list-renderer'))return
  if(performance.now()-lastStep<300||step(e.key==='ArrowDown'?1:-1)){e.preventDefault();e.stopImmediatePropagation()}
 }
 // Show the actual player above the feed. A manual popover escapes the reel's
 // transform and clipping without moving the video node or starting a new stream.
 let compact=null,feedObserver=null,feedFrame=0
 const reelSelector='ytd-reel-video-renderer,ytm-reel-item-renderer'
 function activeVideo(){
  const active=document.querySelector('ytd-reel-video-renderer[is-active],ytm-reel-item-renderer[active]')
  let best=null,score=0
  for(const video of videos){
   if(!ready(video)||video.error)continue
   const reel=video.closest(reelSelector)
   if(active&&reel&&active!==reel)continue
   const rect=(reel||video).getBoundingClientRect()
   const visible=area(rect)
   if(!visible&&!(reel&&reel===active))continue
   const rank=1+(reel&&reel===active?4:0)+(video.paused?0:2)+visible/Math.max(1,innerWidth*innerHeight)
   if(rank>score){best=video;score=rank}
  }
  return best
 }
 function releaseVideo(){
  if(!compact)return
  const {video,popover,controls}=compact
  video.removeEventListener('volumechange',updateVolume)
  compact=null
  if(video.matches(':popover-open'))video.hidePopover()
  video.removeAttribute('data-ayana-short')
  if(popover===null)video.removeAttribute('popover')
  else video.setAttribute('popover',popover)
  if(controls)video.controls=true
 }
 // Separate top-layer controls keep the player and its original DOM parent intact.
 const threadSignal='https://ayana.invalid/shorts-comments'
 const panelSelector='ytd-engagement-panel-section-list-renderer[target-id*="comments"]'
 let strip=null,notice=null,sharing=null,noticeTimer=0,threadPanel=null,threadOpen=false,threadTimer=0
 let oldPanelPopover=null,threadAttempt='',likeTimer=0,toolbarPath=''
 function actionButton(kind){
  const reel=compact?.video.closest(reelSelector)||document.querySelector('ytd-reel-video-renderer[is-active],ytm-reel-item-renderer[active]')||document.querySelector('ytd-shorts')
  if(!reel)return
  const root=reel.querySelector('reel-action-bar-view-model,#actions,ytd-reel-player-overlay-renderer')||reel
  if(kind==='like'){
   const button=root.querySelector('like-button-view-model button,#like-button button,yt-like-button-view-model button,toggle-button-view-model button[aria-pressed]')
   if(button&&!/не нравится|dislike|don't like/i.test(button.getAttribute('aria-label')||''))return button
  }
  if(kind==='comments'){
   const button=root.querySelector('#comments-button button,#comment-button button,[aria-controls*="comments"]')
   if(button)return button
  }
  return [...root.querySelectorAll('button')].find(b=>{
   const label=b.getAttribute('aria-label')||b.title||''
   return kind==='comments'?/коммент|comment/i.test(label):/нравится|\blike\b/i.test(label)&&!/не нравится|dislike|don't like/i.test(label)
  })
 }
 function showMessage(message){
  if(!notice)return
  clearTimeout(noticeTimer)
  notice.textContent=message
  if(!notice.matches(':popover-open'))notice.showPopover()
  noticeTimer=setTimeout(()=>notice?.hidePopover(),3200)
 }
 function updateLike(){
  if(!strip)return
  const on=actionButton('like')?.getAttribute('aria-pressed')==='true'
  strip.querySelector('[data-short=like]').setAttribute('aria-pressed',String(on))
 }
 function like(){
  const target=actionButton('like')
  if(!target||target.disabled){showMessage(en?'Likes unavailable':'Лайки недоступны');return}
  const before=target.getAttribute('aria-pressed')
  target.click();updateLike()
  clearTimeout(likeTimer)
  likeTimer=setTimeout(()=>{
   updateLike()
   if(target.isConnected&&target.getAttribute('aria-pressed')===before)
    showMessage(en?'Like not saved. Check your YouTube sign-in.':'Лайк не сохранён. Проверьте вход в YouTube.')
  },1100)
 }
 function layer(name){
  const el=document.createElement('div')
  el.dataset.ayanaLayer=name;el.setAttribute('popover','manual')
  document.documentElement.append(el)
  return el
 }
 function tool(parent,key,label,d,run){
  const btn=document.createElement('button')
  btn.type='button';btn.dataset.short=key;btn.title=label;btn.setAttribute('aria-label',label)
  const ns='http://www.w3.org/2000/svg',svg=document.createElementNS(ns,'svg'),path=document.createElementNS(ns,'path')
  svg.setAttribute('viewBox','0 0 24 24');path.setAttribute('d',d);svg.append(path);btn.append(svg)
  btn.onclick=e=>{e.stopPropagation();run()}
  parent.append(btn)
  return btn
 }
 function share(){
  if(sharing){sharing.remove();sharing=null;return}
  const box=sharing=layer('share')
  const field=document.createElement('input')
  field.readOnly=true;field.value='https://www.youtube.com'+location.pathname
  field.setAttribute('aria-label',en?'Short link':'Ссылка на Shorts')
  field.onclick=()=>field.select()
  box.append(field)
  tool(box,'copy',en?'Copy link':'Копировать ссылку','M9 9h12v12H9z M5 15H3V3h12v2',async()=>{
   try{await navigator.clipboard.writeText(field.value)}
   catch{field.select();if(!document.execCommand('copy')){showMessage(en?'Press Ctrl+C':'Нажмите Ctrl+C');return}}
   if(box!==sharing)return
   share();showMessage(en?'Link copied':'Ссылка скопирована')
  })
  tool(box,'cancel',en?'Close':'Закрыть','M6 6l12 12M6 18 18 6',share)
  box.showPopover();field.select()
 }
 let sound=null,shortLevel=null,lastVolume=.7
 function updateVolume(){
  const v=compact?.video
  if(!sound||!v)return
  const muted=v.muted||v.volume===0
  if(!muted)lastVolume=v.volume
  const slider=sound.querySelector('input'),btn=sound.querySelector('button')
  slider.value=muted?0:Math.round(100*v.volume)
  slider.title=slider.value+'%'
  const title=muted?(en?'Unmute':'Включить звук'):(en?'Mute':'Выключить звук')
  btn.title=title;btn.setAttribute('aria-label',title)
  btn.querySelector('path').setAttribute('d','M3 9h4l5-4v14l-5-4H3z '+(muted?'M16 9l6 6m0-6-6 6':'M16 8q4 4 0 8M19 5q7 7 0 14'))
 }
 function changeVolume(level){
  const v=compact?.video
  if(!v)return
  shortLevel=Math.max(0,Math.min(1,level))
  v.volume=shortLevel;v.muted=!shortLevel
  updateVolume()
 }
 function soundControls(){
  if(!sound){
   sound=layer('sound')
   tool(sound,'sound',en?'Volume':'Громкость','',()=>{
    const v=compact?.video
    if(v)changeVolume(v.muted||!v.volume?lastVolume:0)
   })
   const slider=document.createElement('input')
   slider.type='range';slider.min=0;slider.max=100
   slider.setAttribute('aria-label',en?'Volume':'Громкость')
   slider.oninput=()=>changeVolume(slider.valueAsNumber/100)
   slider.onkeydown=e=>e.stopPropagation()
   sound.append(slider)
  }
  if(!sound.matches(':popover-open'))sound.showPopover()
  updateVolume()
 }
 function toolbar(){
  soundControls()
  if(!strip){
   strip=layer('tools');notice=layer('notice');notice.setAttribute('role','status')
   tool(strip,'previous',en?'Previous Short':'Предыдущий ролик','M5 15l7-7 7 7',()=>step(-1))
   tool(strip,'next',en?'Next Short':'Следующий ролик','M5 9l7 7 7-7',()=>step(1))
   tool(strip,'like',en?'Like':'Нравится','M7 10v11H3V10h4l4-7q4-1 3 4l-.5 2H19q3 0 2 4l-2 7q-.5 1-2 1H7',like)
   tool(strip,'comments',en?'Comments':'Комментарии','M20.5 11.5a8.6 8.6 0 0 1-12 8L3 21l1.6-5a8.6 8.6 0 1 1 15.9-4.5ZM8 10h8m-8 4h5',()=>{
    const button=actionButton('comments')
    if(!threadOpen&&(!button||button.disabled||button.getAttribute('aria-disabled')==='true')){
     showMessage(en?'Comments unavailable':'Комментарии недоступны');return
    }
    window.open(threadSignal,'_blank')
   })
   tool(strip,'share',en?'Share':'Поделиться','M8 11l8-5M8 13l8 5M8 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0M22 5a3 3 0 1 1-6 0 3 3 0 0 1 6 0M22 19a3 3 0 1 1-6 0 3 3 0 0 1 6 0',share)
  }
  if(toolbarPath!==location.pathname){
   if(sharing)share()
   toolbarPath=location.pathname
   clearTimeout(likeTimer)
   notice.hidePopover()
  }
  if(!strip.matches(':popover-open'))strip.showPopover()
  updateLike()
  strip.querySelector('[data-short=comments]').setAttribute('aria-pressed',String(threadOpen))
  if(threadOpen)displayThread()
 }
 function detachThread(){
  if(!threadPanel)return
  const p=threadPanel;threadPanel=null
  if(p.matches(':popover-open'))p.hidePopover()
  p.removeAttribute('data-ayana-comments')
  if(oldPanelPopover===null)p.removeAttribute('popover')
  else p.setAttribute('popover',oldPanelPopover)
 }
 function displayThread(){
  if(!threadOpen||!feedStyle)return
  const p=[...document.querySelectorAll(panelSelector)].find(x=>x.getAttribute('visibility')?.endsWith('_EXPANDED'))
  if(p){
   clearTimeout(threadTimer)
   if(p!==threadPanel){
    detachThread();threadPanel=p
    oldPanelPopover=p.getAttribute('popover')
    p.setAttribute('popover','manual');p.setAttribute('data-ayana-comments','')
   }
   if(!p.matches(':popover-open'))p.showPopover()
   threadAttempt=location.pathname
   return
  }
  if(threadPanel&&threadAttempt===location.pathname){
   detachThread();window.open(threadSignal+'/close','_blank');return
  }
  detachThread()
  if(threadAttempt===location.pathname)return
  const button=actionButton('comments')
  if(!button||button.disabled){showMessage(en?'Comments unavailable':'Комментарии недоступны');window.open(threadSignal+'/close','_blank');return}
  threadAttempt=location.pathname;button.click()
  clearTimeout(threadTimer)
  threadTimer=setTimeout(()=>{
   if(threadOpen&&!threadPanel){
    showMessage(en?'Comments unavailable':'Комментарии недоступны')
    window.open(threadSignal+'/close','_blank')
   }
  },4000)
 }
 function thread(open){
  if(!feedStyle)return
  threadOpen=open;threadAttempt=''
  clearTimeout(threadTimer)
  if(!open){
   const close=threadPanel?.querySelector('#visibility-button button,#close-button button,button[aria-label="Close"],button[aria-label="Закрыть"]')
   detachThread()
   close?.click()
  }
  if(strip)toolbar()
 }
 function topLayersOff(){
  clearTimeout(noticeTimer);clearTimeout(likeTimer);clearTimeout(threadTimer)
  detachThread();threadOpen=false;threadAttempt='';toolbarPath=''
  sound?.remove();sound=null;shortLevel=null
  strip?.remove();sharing?.remove();notice?.remove()
  strip=sharing=notice=null
 }
 function displayShort(){
  feedFrame=0
  if(!feedStyle)return
  const video=feedPage()?activeVideo():null
  if(!video){releaseVideo();return}
  if(video!==compact?.video){
   releaseVideo()
   compact={video,popover:video.getAttribute('popover'),controls:video.controls}
   video.addEventListener('volumechange',updateVolume)
   if(shortLevel!==null)changeVolume(shortLevel)
   video.setAttribute('data-ayana-short','')
   video.setAttribute('popover','manual')
  }
  if(video.controls)video.controls=false
  if(!video.matches(':popover-open')){
   strip?.hidePopover();sound?.hidePopover()
   if(threadPanel?.matches(':popover-open'))threadPanel.hidePopover()
   try{video.showPopover()}catch{releaseVideo();return}
  }
  toolbar()
 }
 function updateShort(){
  if(feedStyle&&!feedFrame)feedFrame=requestAnimationFrame(displayShort)
 }
 function clickShort(e){
  if(e.target!==compact?.video||e.button!==0)return
  e.stopImmediatePropagation()
  e.preventDefault()
  const v=compact.video
  if(e.type==='dblclick'){
   if(e.isTrusted)window.open('https://ayana.invalid/shorts-popout','_blank')
  }else if(v.paused)v.play().catch(()=>{})
  else v.pause()
 }
 function compactEvents(enable){
  const listen=enable?'addEventListener':'removeEventListener'
  for(const name of ['playing','loadeddata','emptied','error','yt-navigate-finish'])document[listen](name,updateShort,true)
  for(const name of ['click','dblclick'])window[listen](name,clickShort,true)
  window[listen]('resize',updateShort,true)
  window[listen]('scrollend',updateShort,true)
  window[listen]('wheel',wheel,{capture:true,passive:false})
  window[listen]('keydown',arrows,true)
 }
 function shorts(enable,side=false){
  if(!enable){
   compactEvents(false)
   topLayersOff();feedObserver?.disconnect();feedObserver=null
   cancelAnimationFrame(feedFrame);feedFrame=0
   releaseVideo()
   feedStyle?.remove();feedStyle=null;refresh();return true
  }
  if(!feedPage())return false
  if(feedStyle){updateShort();return true}
  if(!side&&probe()<=0)return false
  candidate=null
  feedStyle=document.createElement('style')
  feedStyle.textContent=`
   :root{--ayana-reel:100vw}
   @media (min-aspect-ratio:3/5){:root{--ayana-reel:round(nearest,56.25vh,1px)}}
   [data-ayana-comments]:popover-open:not([hidden]){
    position:fixed!important;inset:0 0 0 var(--ayana-reel)!important;box-sizing:border-box!important;
    display:flex!important;flex-direction:column!important;transform:none!important;visibility:visible!important;
    pointer-events:auto!important;opacity:1!important;transition:none!important;animation:none!important;
    width:calc(100vw - var(--ayana-reel))!important;max-width:none!important;min-width:0!important;
    height:100vh!important;max-height:100vh!important;overflow:auto!important;margin:0!important;
    background:var(--yt-spec-base-background,#fff)!important;overscroll-behavior:contain;border:0!important;border-radius:0!important
   }
   [data-ayana-comments] #content.ytd-engagement-panel-section-list-renderer{min-height:0!important;overflow:auto!important}
   [data-ayana-layer]:popover-open{
    position:fixed;inset:auto;display:flex;align-items:center;gap:7px;box-sizing:border-box;
    overflow:visible;border:0;margin:0;padding:0;background:transparent;color:#fff;font:600 13px "Segoe UI",sans-serif;
    left:calc(var(--ayana-reel) - 11px);bottom:14px;transform:translateX(-100%);flex-direction:column
   }
   [data-ayana-layer] button{box-sizing:border-box;background:#191720c9;backdrop-filter:blur(8px);
    border:1px solid #ffffff36;color:white;border-radius:50%;cursor:pointer;display:grid;place-items:center;
    padding:0;width:clamp(29px,6.7vh,39px);aspect-ratio:1;box-shadow:0 1px 5px #0003}
   [data-ayana-layer] button:hover{background:#332c3df5;color:#ffb4d2}
   [data-ayana-layer] button:focus-visible{outline:2px solid #ff92b9}
   [data-ayana-layer] button[aria-pressed=true]{color:#2c1421;background:#ff92b9}
   [data-ayana-layer] button svg{width:53%;height:auto;fill:none;stroke:currentColor;stroke-width:1.9;stroke-linecap:round;stroke-linejoin:round}
   [data-ayana-layer] button[data-short=next]{margin-bottom:clamp(0px,3vh,20px)}
   [data-ayana-layer=sound]:popover-open{left:10px;bottom:14px;transform:none;flex-direction:row;background:#191720c9;padding-right:10px;border-radius:22px;gap:4px}
   [data-ayana-layer=sound] input{appearance:auto;width:clamp(38px,calc(var(--ayana-reel) - 132px),104px);height:22px;margin:0;accent-color:#ff92b9;cursor:pointer}
   [data-ayana-layer=share]:popover-open,[data-ayana-layer=notice]:popover-open{
    left:9px;top:10px;bottom:auto;transform:none;flex-direction:row;width:calc(var(--ayana-reel) - 18px);padding:8px;
    background:#19161ff5;box-shadow:0 3px 14px #0004;gap:5px;border-radius:14px;line-height:1.4
   }
   [data-ayana-layer=share] input{min-width:0;flex:1;background:#ffffff0e;color:#fff;font:13px "Segoe UI";border:none;border-radius:9px;padding:8px}
   [data-ayana-layer=share] button{width:30px}
   [data-ayana-layer]::backdrop,[data-ayana-comments]::backdrop{background:transparent!important;pointer-events:none!important}
   html,body{scrollbar-width:none!important}
   ytd-shorts:has(ytd-reel-video-renderer[is-active]) ytd-reel-video-renderer:not([is-active]),
   ytm-shorts:has(ytm-reel-item-renderer[active]) ytm-reel-item-renderer:not([active]){visibility:hidden!important}
   ytd-app #masthead-container,ytd-mini-guide-renderer,ytd-app #guide,ytm-mobile-topbar-renderer,
   ytd-shorts #navigation-button-up,ytd-shorts #navigation-button-down{display:none!important}
   ytd-app #page-manager{margin:0!important;padding:0!important}
   ytd-shorts,ytd-shorts #shorts-container{height:100vh!important;max-height:100vh!important}
   video[data-ayana-short]:popover-open{
    position:fixed!important;inset:0!important;display:block!important;box-sizing:border-box!important;
    width:var(--ayana-reel)!important;height:100vh!important;max-width:none!important;max-height:none!important;
    min-width:0!important;min-height:0!important;margin:0!important;padding:0!important;
    border:0!important;border-radius:0!important;transform:none!important;transition:none!important;
    object-fit:contain!important;object-position:center!important;background:black!important;
    visibility:visible!important;opacity:1!important;pointer-events:auto!important;cursor:pointer!important
   }
   video[data-ayana-short]::backdrop{background:black!important}
  `
  document.documentElement.append(feedStyle)
  hide()
  compactEvents(true)
  feedObserver=new MutationObserver(records=>{
   for(const r of records){
    if(r.target===strip||strip?.contains(r.target))continue
    if(r.attributeName==='aria-pressed'&&!r.target.closest('reel-action-bar-view-model,#actions,ytd-reel-player-overlay-renderer'))continue
    if(r.attributeName==='visibility'&&(!threadOpen||!r.target?.matches(panelSelector)))continue
    if(r.type==='attributes'||compact&&!compact.video.isConnected){updateShort();return}
    for(const node of r.addedNodes){
     if(node.nodeType===1&&(node.matches('video,reel-action-bar-view-model')||node.querySelector('video')||threadOpen&&node.matches(panelSelector))){updateShort();return}
    }
   }
  })
  feedObserver.observe(document.documentElement,{subtree:true,childList:true,attributeFilter:['is-active','active','controls','aria-pressed','visibility']})
  displayShort()
  return true
 }
 Object.defineProperty(window,slot,{value:Object.freeze({probe,run,shorts,step,thread,autoShorts,status:()=>result})})
 if(!document.pictureInPictureEnabled||!window.HTMLVideoElement?.prototype.requestPictureInPicture)return
 function hide(){
  clearTimeout(fade)
  if(frame){cancelAnimationFrame(frame);frame=0}
  if(host)host.remove()
  target=null
 }
 function refresh(){
  if(!button)return
  const returning=!!current()||!!feedStyle
  const caption=returning?(en?'Back to tab':'Вернуть во вкладку'):(en?'Pop out video':'Мини-плеер')
  label.textContent=caption
  button.title=caption+' · Alt+P'
  button.setAttribute('aria-label',caption)
 }
 function create(){
  host=document.createElement('span')
  host.setAttribute('data-ayana-mini','')
  for(const [k,v] of Object.entries({all:'initial',position:'fixed',display:'block',width:'max-content',height:'32px',
   transform:'translateX(-50%)','z-index':'2147483647','pointer-events':'auto',isolation:'isolate'}))host.style.setProperty(k,v,'important')
  const root=host.attachShadow({mode:'closed'})
  button=document.createElement('button')
  button.type='button'
  Object.assign(button.style,{display:'inline-flex',alignItems:'center',height:'32px',padding:'0 13px 0 11px',gap:'8px',
   background:'rgba(28,24,34,.93)',border:'1px solid rgba(255,187,214,.4)',borderRadius:'18px',color:'#fff6fa',
   font:'600 12px "Segoe UI",sans-serif',whiteSpace:'nowrap',cursor:'pointer',boxShadow:'0 3px 14px #0005',
   transition:'background .13s',userSelect:'none',direction:'ltr'})
  const ns='http://www.w3.org/2000/svg',svg=document.createElementNS(ns,'svg')
  svg.setAttribute('viewBox','0 0 24 24')
  svg.setAttribute('width','18');svg.setAttribute('height','18')
  const icon=document.createElementNS(ns,'path')
  icon.setAttribute('d','M21 10V6Q21 4 19 4H5Q3 4 3 6V16Q3 18 5 18H9M13 13H21V20H13Z')
  icon.setAttribute('fill','none');icon.setAttribute('stroke','#ff95bc')
  icon.setAttribute('stroke-width','2');icon.setAttribute('stroke-linejoin','round');icon.setAttribute('stroke-linecap','round')
  svg.append(icon)
  label=document.createElement('span')
  button.append(svg,label);root.append(button);refresh()
  button.onpointerenter=()=>{clearTimeout(fade);button.style.background='#493040'}
  button.onpointerleave=()=>{button.style.background='rgba(28,24,34,.93)';fade=setTimeout(hide,1600)}
  button.onpointerdown=e=>e.stopPropagation()
  button.onclick=e=>{
   e.preventDefault();e.stopPropagation()
   if(!e.isTrusted||!target||!usable(target))return
   if(isFeed()&&!current()){
    hide();window.open('https://ayana.invalid/shorts-popout','_blank');return
   }
   candidate=target
   hide()
   // Request the player in the same gesture, including in cross-origin frames.
   run(false,true)
  }
 }
 function update(){
  frame=0
  if(feedStyle||document.hidden||document.fullscreenElement||!videos.length){hide();return}
  let video=null,rect,rank=0
  for(const v of videos){
   if(!usable(v))continue
   const r=v.getBoundingClientRect()
   if(r.width<210||r.height<110||x<r.left||x>r.right||y<r.top||y>r.bottom||area(r)<15000)continue
   if(getComputedStyle(v).visibility==='hidden')continue
   const weight=area(r)+(v.paused?0:100000000)
   if(weight>rank){rank=weight;video=v;rect=r}
  }
  if(!video){hide();return}
  if(!host)create()
  if(target!==video)refresh()
  target=video
  const left=(Math.max(0,rect.left)+Math.min(innerWidth,rect.right))/2
  const top=Math.max(0,rect.top)+12
  if(top+35>Math.min(innerHeight,rect.bottom)){hide();return}
  if(host.style.left!==Math.round(left)+'px')host.style.setProperty('left',Math.round(left)+'px','important')
  if(host.style.top!==Math.round(top)+'px')host.style.setProperty('top',Math.round(top)+'px','important')
  if(!host.isConnected)document.documentElement.append(host)
  clearTimeout(fade);fade=setTimeout(hide,2000)
 }
 window.addEventListener('pointermove',e=>{
  if(feedStyle||e.target===host||!e.isTrusted||e.pointerType==='touch'||(!videos.length&&!host))return
  x=e.clientX;y=e.clientY
  if(!frame)frame=requestAnimationFrame(update)
 },{capture:true,passive:true})
 window.addEventListener('pointerout',e=>{if(!e.relatedTarget)hide()},true)
 for(const name of ['scroll','resize','pagehide','fullscreenchange','visibilitychange'])window.addEventListener(name,hide,{capture:true,passive:true})
 document.addEventListener('enterpictureinpicture',refresh,true)
 document.addEventListener('leavepictureinpicture',refresh,true)
})()
