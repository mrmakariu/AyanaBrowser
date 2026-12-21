(()=>{
 'use strict'
 const id=Symbol.for('ayana.media.release')
 if(window[id])return
 const proto=HTMLMediaElement.prototype,play=proto.play,pause=proto.pause
 const pending=new Map(),contexts=new Map(),restore=[]
 let held=true
 function defer(el){
   if(!pending.has(el)){
     let accept,fail
     const wait=new Promise((yes,no)=>{accept=yes;fail=no})
     wait.catch(()=>{})
     pending.set(el,{accept,fail,wait})
   }
   return pending.get(el)
 }
 function holdPlay(){
   if(!held||!(this instanceof HTMLMediaElement))return play.apply(this,arguments)
   return defer(this).wait
 }
 function holdPause(){
   const request=pending.get(this)
   if(request){
     pending.delete(this)
     request.fail(new DOMException('Playback cancelled','AbortError'))
   }
   return pause.apply(this,arguments)
 }
 function intercept(event){
   const el=event.target
   if(!held||!(el instanceof HTMLMediaElement))return
   event.stopImmediatePropagation()
   defer(el)
   pause.call(el)
 }
 proto.play=holdPlay
 proto.pause=holdPause
 for(const name of ['play','playing'])window.addEventListener(name,intercept,true)
 // Suspend Web Audio as well, including audio created before any DOM element exists.
 for(const name of ['AudioContext','webkitAudioContext']){
   const Native=window[name]
   if(!Native)continue
   const wrapper=new Proxy(Native,{construct(target,args,ctor){
     const ctx=Reflect.construct(target,args,ctor)
     if(!held)return ctx
     const resume=ctx.resume,suspend=ctx.suspend
     const item={resume,wants:true}
     contexts.set(ctx,item)
     suspend.call(ctx).catch(()=>{})
     ctx.resume=function(){
       if(!held)return resume.call(this)
       item.wants=true
       return Promise.resolve()
     }
     ctx.suspend=function(){item.wants=false;return suspend.call(this)}
     return ctx
   }})
   window[name]=wrapper
   restore.push(()=>{if(window[name]===wrapper)window[name]=Native})
 }
 window[id]=()=>{
   if(!held)return
   held=false
   delete window[id]
   if(proto.play===holdPlay)proto.play=play
   if(proto.pause===holdPause)proto.pause=pause
   for(const name of ['play','playing'])window.removeEventListener(name,intercept,true)
   for(const undo of restore)undo()
   for(const [ctx,item] of contexts){
     delete ctx.resume;delete ctx.suspend
     if(item.wants&&ctx.state!=='closed')item.resume.call(ctx).catch(()=>{})
   }
   contexts.clear()
   // YouTube sometimes waits for visibility before ever calling play().
   if(window===top&&/^(www\.|m\.)?youtube\.com$/.test(location.hostname)&&
      /^\/(watch$|shorts\/)/.test(location.pathname)&&new URLSearchParams(location.search).get('autoplay')!=='0'){
     const main=document.querySelector('video.html5-main-video')
     if(main&&!main.ended)defer(main)
   }
   for(const [el,request] of pending){
     if(el instanceof HTMLVideoElement&&!el.isConnected){
       request.fail(new DOMException('Video removed','AbortError'));continue
     }
     play.call(el).then(request.accept,request.fail)
   }
   pending.clear()
 }
})()
