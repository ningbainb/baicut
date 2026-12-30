import { readFileSync, writeFileSync, mkdirSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { createRequire } from 'node:module'
import { once } from 'node:events'
import { spawn } from 'node:child_process'
import { join } from 'node:path'
import { lettering } from './lettering.mjs'
import { duration, curves, makeLayers, sample } from './film.mjs'

const { Resvg }=createRequire(import.meta.url)('@resvg/resvg-js')
const dir=fileURLToPath(new URL('../../src/BaiCut.Desktop/Assets/',import.meta.url))
const icon=readFileSync(join(dir,'BaiCut.svg'),'utf8')
const layers=makeLayers(icon)
const svg=(body,viewBox='0 0 1920 1080')=>'<svg xmlns="http://www.w3.org/2000/svg" viewBox="'+viewBox+'">'+body+'</svg>'
const raster=(source,width)=>new Resvg(source,{fitTo:{mode:'width',value:width}}).render()
const fmt=n=>Number(n.toFixed(7))
function buildIcon(){
  // Small shell sizes are rasterised independently. Enlarge the clearances to
  // preserve the two notches on the left of the monogram, even at 100% scale.
  const sizes=[16,20,24,28,32,40,48,56,64,72,80,96,128,256]
  const frames=sizes.map(size=>{
    let source=icon
    if(size<=32){
      source=source.replace('id="upper"','id="upper" transform="translate(0 -19)"')
        .replace('id="lower"','id="lower" transform="translate(0 19)"')
        .replace('stroke-width="86"','stroke-width="81"')
    }
    return raster(source,size).asPng()
  })
  const header=Buffer.alloc(6+16*frames.length)
  header.writeUInt16LE(1,2)
  header.writeUInt16LE(frames.length,4)
  let offset=header.length
  frames.forEach((png,i)=>{
    const pos=6+16*i
    header[pos]=header[pos+1]=sizes[i]&255
    header.writeUInt16LE(1,pos+4)
    header.writeUInt16LE(32,pos+6)
    header.writeUInt32LE(png.length,pos+8)
    header.writeUInt32LE(offset,pos+12)
    offset+=png.length
  })
  writeFileSync(join(dir,'BaiCut.ico'),Buffer.concat([header,...frames]))
  writeFileSync(join(dir,'BaiCut.png'),raster(icon,1024).asPng())
}

const vector=l=>'<svg x="'+(-l.width/2)+'" y="'+(-l.height/2)+'" width="'+l.width+'" height="'+l.height+
  '" viewBox="'+l.box+'">'+l.art.replace(/ id="[^"]+"/g,'')+'</svg>'
const wrap=(key,v)=> key==='x'?'translate('+v+' 0)':key==='y'?'translate(0 '+v+')':key==='scale'?'scale('+v+')':'rotate('+v+')'
function animated(l){
  let g=vector(l)
  for(const key of ['scale','angle','x','y','opacity']){
    let tr=l.tracks[key]
    if(!tr) continue
    tr=[...tr,[duration,tr.at(-1)[1],'linear']]
    const att=key==='opacity'?'opacity':'transform'
    const fallback=key==='opacity'?tr.at(-1)[1]:wrap(key,tr.at(-1)[1])
    const type=att==='opacity'?'animate attributeName="opacity"':'animateTransform attributeName="transform" type="'+wrap(key,1).split('(')[0]+'"'
    const values=tr.map(([,v])=>key==='x'?v+' 0':key==='y'?'0 '+v:v).join(';')
    const times=tr.map(([t])=>fmt(t/duration)).join(';')
    const splines=tr.slice(1).map(([,,e='soft'])=>curves[e].join(' ')).join(';')
    const motion='<'+type+' data-key="'+key+'" dur="'+duration+'s" values="'+values+'" keyTimes="'+times+
      '" keySplines="'+splines+'" calcMode="spline" fill="freeze"/>'
    g='<g '+att+'="'+fallback+'">'+motion+g+'</g>'
  }
  return '<g id="'+l.id+'" data-layer="'+l.kind+'">'+g+'</g>'
}

export function frame(time,view='0 0 1920 1080'){
  let body='<rect width="1920" height="1080" fill="#fff"/>'
  for(const l of layers){
    const opacity=sample(l.tracks.opacity,time,1)
    if(opacity<.0005) continue
    const x=960+sample(l.tracks.x,time), y=540+sample(l.tracks.y,time)
    const scale=sample(l.tracks.scale,time,1), angle=sample(l.tracks.angle,time)
    body+='<g opacity="'+opacity+'" transform="translate('+x+' '+y+') rotate('+angle+') scale('+scale+')">'+vector(l)+'</g>'
  }
  return svg(body,view)
}
function writeBrand(){
  buildIcon()
  const film=svg('<title>ningbainb · baicut</title>\n<rect width="1920" height="1080" fill="#fff"/>\n<g transform="translate(960 540)" data-duration="'+duration+'">\n'+layers.map(animated).join('\n')+'\n</g>')+'\n'
  writeFileSync(join(dir,'BaiCutIntro.svg'),film)
}

async function preview(folder){
  mkdirSync(folder,{recursive:true})
  for(const t of [.58,1.20,1.35,1.46,1.56,1.68,1.85,2.15,2.85]) writeFileSync(join(folder,'still-'+t+'.png'),raster(frame(t),960).asPng())
  writeFileSync(join(folder,'baicut.png'),raster(frame(2.85),3840).asPng())
  const mark=icon.match(/<g id="mark"[\s\S]*?<\/g>/)[0]
  writeFileSync(join(folder,'baicut-mark.svg'),svg(mark,'128 128 768 768'))
  writeFileSync(join(folder,'baicut-reverse.svg'),svg(mark.replace('#000','#fff'),'128 128 768 768'))
  const logo=lettering('baicut',23,3)
  writeFileSync(join(folder,'baicut-wordmark.svg'),svg(logo.svg,'-6 -24 '+(logo.width+12)+' 132'))
  if (!process.argv.includes('--movie')) return
  const output=join(folder,'baicut-4k.mp4')
  // Only the centre contains artwork. Add the white margins in the encoder to avoid
  // allocating an 8-megapixel JS bitmap for every frame. No fonts or audio inputs.
  const motion=join(folder,'baicut-120fps.mp4')
  // Supersample in time at 120 Hz. The 4K path has a small shutter window,
  // while the lightweight high-refresh preview preserves every instant.
  const filter = '[0:v]format=yuv420p,split=2[a][b];'+
    '[a]scale=1344:840:flags=lanczos,pad=1920:1080:(ow-iw)/2:(oh-ih)/2:white[fast];'+
    '[b]tmix=frames=3:weights=1 2 1,fps=60,pad=3840:2160:(ow-iw)/2:(oh-ih)/2:white[uhd]'
  const encode = ['-an','-c:v','libx264','-threads','3','-crf','12','-preset','veryfast','-movflags','+faststart']
  const ff=spawn('ffmpeg',['-hide_banner','-loglevel','error','-nostdin','-y','-f','rawvideo','-pix_fmt','rgba',
    '-s','2688x1680','-r','120','-i','-','-filter_complex_threads','3','-filter_complex',filter,
    '-map','[fast]',...encode,motion,'-map','[uhd]',...encode,output],
    {windowsHide:true,stdio:['pipe','ignore','inherit']})
  const done=once(ff,'close')
  for(let i=0;i<Math.round(duration*120);i++){
    const pixels=raster(frame(i/120,'288 120 1344 840'),2688).pixels
    if(!ff.stdin.write(pixels))await once(ff.stdin,'drain')
  }
  ff.stdin.end()
  if((await done)[0]!==0)throw Error('Encoder failed')
}

if(process.argv[2]==='--preview') await preview(process.argv[3])
else writeBrand()
