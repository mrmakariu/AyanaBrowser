'use strict'
// Use the original animated GIF and its own per-frame timing.
// Decode once for both surfaces, paint only the current frame and release it.
const gifPlayback=(()=>{
 const unavailable=new Set()
 let playing=null
 function stop(){
  const p=playing
  if(!p)return
  playing=null
  for(const el of p.targets)if(!el.isConnected)release(el)
  p.controller.abort()
  clearTimeout(p.timer)
  p.frame?.close()
  p.decoder?.close()
  p.targets=[]
  p.pixels=null
 }
 function release(root){
  if(!root)return
  for(const canvas of root.querySelectorAll('canvas.film')){
   canvas.disposeFrame?.()
   canvas.remove()
  }
 }
 function fallback(el,file){
  release(el)
  el.style.backgroundImage='url("'+file+'"),url("'+el.dataset.art+'")'
 }
 function fail(p){
  if(playing!==p)return
  unavailable.add(p.file)
  for(const el of p.targets)fallback(el,p.file)
  stop()
 }
 // Reuse a single texture for the decoded BGRA pixels instead of allocating
 // a separate GPU resource for every frame in the 8-second sequence.
 function renderer(el,frame){
  const c=document.createElement('canvas')
  c.className='film'
  c.width=frame.displayWidth
  c.height=frame.displayHeight
  c.setAttribute('aria-hidden','true')
  const gl=c.getContext('webgl2',{alpha:false,antialias:false,depth:false,stencil:false})
  if(!gl)throw Error('Missing drawing surface')
  const program=gl.createProgram()
  function shader(type,source){
   const shader=gl.createShader(type)
   gl.shaderSource(shader,'#version 300 es\n'+source)
   gl.compileShader(shader)
   gl.attachShader(program,shader)
   gl.deleteShader(shader)
  }
  shader(gl.VERTEX_SHADER,`
   out vec2 uv;
   void main(){
    vec2 p=vec2((gl_VertexID<<1)&2,gl_VertexID&2);
    uv=vec2(p.x,1.-p.y);
    gl_Position=vec4(p*2.-1.,0.,1.);
   }`)
  shader(gl.FRAGMENT_SHADER,`
   precision highp float;
   in vec2 uv;
   uniform sampler2D screen;
   out vec4 color;
   void main(){color=vec4(texture(screen,uv).${frame.format.startsWith('B')?'bgr':'rgb'},1.);}`)
  gl.linkProgram(program)
  if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error('Video shader error')
  gl.useProgram(program)
  const texture=gl.createTexture()
  gl.bindTexture(gl.TEXTURE_2D,texture)
  gl.texStorage2D(gl.TEXTURE_2D,1,gl.RGBA8,c.width,c.height)
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR)
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE)
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE)
  gl.disable(gl.DITHER)
  c.disposeFrame=()=>{
   c.present=null
   c.disposeFrame=null
   gl.deleteTexture(texture)
   gl.useProgram(null)
   gl.deleteProgram(program)
   gl.getExtension('WEBGL_lose_context')?.loseContext()
  }
  el.prepend(c)
  c.present=pixels=>{
   if(gl.isContextLost())throw Error('Context unavailable')
   gl.texSubImage2D(gl.TEXTURE_2D,0,0,0,c.width,c.height,gl.RGBA,gl.UNSIGNED_BYTE,pixels)
   gl.drawArrays(gl.TRIANGLES,0,3)
  }
  return c
 }
 async function next(p){
  try{
   const {image}=await p.decoder.decode({frameIndex:p.index})
   if(playing!==p){image.close();return}
   p.frame=image
   if(!p.pixels){
    if(!['BGRA','BGRX','RGBA','RGBX'].includes(image.format))throw Error('Unexpected image format')
    p.pixels=new Uint8Array(image.displayWidth*image.displayHeight*4)
   }
   await image.copyTo(p.pixels,{layout:[{offset:0,stride:image.displayWidth*4}]})
   if(playing!==p)return
   const render=()=>{
    if(playing!==p)return
    try{
     const now=performance.now()
     const delay=(image.duration||40000)/1000
     for(const el of p.targets){
      const canvas=el.querySelector(':scope > canvas.film')||renderer(el,image)
      canvas.present(p.pixels)
     }
     image.close()
     p.frame=null
     p.due=Math.max(p.due||now,now-delay)+delay
     p.index=(p.index+1)%p.count
     next(p)
    }catch{fail(p)}
   }
   p.timer=setTimeout(render,Math.max(0,p.due-performance.now()))
  }catch{fail(p)}
 }
 async function start(p){
  try{
   const response=await fetch(p.file,{signal:p.controller.signal,credentials:'omit'})
   if(!response.ok)throw Error('GIF unavailable')
   const data=await response.arrayBuffer()
   if(playing!==p)return
   p.decoder=new ImageDecoder({type:'image/gif',data,transfer:[data],preferAnimation:true})
   await p.decoder.tracks.ready
   if(playing!==p)return
   p.count=p.decoder.tracks.selectedTrack.frameCount
   if(!p.count)throw Error('Empty GIF')
   next(p)
  }catch{fail(p)}
 }
 function sync(){
  const targets=[$('#hero'),$('#menuScene')].filter(el=>el?.dataset.film&&!el.hidden)
  // A menu may be rebuilt without a navigation. Explicitly release its old context.
  if(playing)for(const el of playing.targets)if(!el.isConnected)release(el)
  const file=targets[0]?.dataset.film
  if(!file||document.hidden){stop();return}
  if(playing?.file===file){playing.targets=targets;return}
  stop()
  if(!('ImageDecoder' in window)||unavailable.has(file)){
   for(const el of targets)fallback(el,file)
   return
  }
  playing={file,targets,index:0,due:0,controller:new AbortController()}
  start(playing)
 }
 return {sync,stop,release,position:()=>playing?.index}
})()
