// Shared, finite 4.20 s clock. In each tuple the optional curve applies to the interval ending there.
// Coordinates use a 1920×1080 stage with the centre at (0,0). The native host supplies the landing.
import { lettering } from './lettering.mjs'

export const duration = 4.20
export const curves = {
  soft: [.37,0,.36,1], ease: [.18,.78,.19,1], coast: [.40,0,.38,1],
  out: [.58,0,.87,.62], linear: [0,0,1,1]
}

export function makeLayers(icon) {
  const layers = []
  const add = (id, box, width, height, art, tracks, kind='') =>
    layers.push({id, box, width, height, art, tracks, kind})

  const author = lettering('ningbain',16,4), last = lettering('b',16)
  const x = .88 * (author.width + 4)/2
  // The final b and all three folds travel together. Opacity, weight and the
  // crease angles transfer the silhouette without a jump between two origins.
  const carryX = [[0,x],[.95,x],[2.14,0,'coast']]
  const carryY = [[0,25],[.62,6,'soft'],[.95,6],[2.14,-50,'coast']]
  add('signature','-8 -24 '+(author.width+16)+' 156', (author.width+16)*.88, 156*.88, author.svg, {
    opacity:[[0,0],[.45,1,'soft'],[.90,1],[1.445,0,'soft']],
    x:[[0,-40.48],[.84,-40.48],[1.96,-327,'coast']],
    y:carryY
  })
  add('last-b','-8 -24 104 156',104*.88,156*.88,last.svg,{
    opacity:[[0,0],[.45,1,'soft'],[1.26,1],[1.72,0,'soft']],
    x:carryX, y:carryY,
    angle:[[0,0],[1.06,0],[1.78,-9]], scale:[[0,1],[1.1,1],[1.98,2.16,'soft']]
  })
  const arc = '<path d="M 2 262 A 260 260 0 1 1 466 423" stroke="#000" stroke-width="1.45" fill="none" stroke-linecap="round"/>'
  for(let i=0;i<2;i++){
    const t=1.29+i*.13
    add('orbit'+i,'0 0 524 524',472+i*73,472+i*73,arc,{
      x:carryX, y:carryY, scale:[[0,.18],[t,.18],[t+1.17,1.09]],
      angle:[[0,-95],[t,-95],[t+1.17,36,'soft']],
      opacity:[[0,0],[t,0],[t+.4,.16-i*.075],[t+1.16,0]]
    })
  }
  const [,start,paths] = icon.match(/(<g id="mark"[^>]*>)([\s\S]*?)<\/g>/)
  for (const [i,id] of ['upper','fold','lower'].entries()){
    const piece=paths.match(new RegExp('<path id="'+id+'"[^>]+/>'))[0]
    const t=[1.30,1.20,1.35][i]
    add(id,'0 0 1024 1024',400,400,start+piece+'</g>',{
      x:carryX, y:carryY,
      angle:[[0,[-26,-10,19][i]],[t,[-26,-10,19][i]],[2.32+i*.04,0,'soft']],
      scale:[[0,.28],[1.24,.28],[2.23,1.012,'coast'],[2.55,1,'soft']],
      opacity:[[0,0],[t,0],[t+.49,1,'soft']]
    },'mark')
  }
  // Reveal the custom lettering with a small travelling delay. Same final
  // advances as the printable wordmark, including the extra space before t.
  const product = lettering('baicut',23,3)
  let cursor = -product.width/2
  for (const [i,ch] of Array.from('baicut').entries()) {
    const glyph=lettering(ch,23,3), t=1.92+i*.038
    if(ch==='t') cursor+=6
    add('letter-'+ch,'-6 -24 '+(glyph.width+12)+' 132',(glyph.width+12)*.554,132*.554,glyph.svg,{
      x:[[0,(cursor+glyph.width/2)*.554]],
      y:[[0,169],[t,169],[t+.63,153,'soft']],
      opacity:[[0,0],[t,0],[t+.52,1,'soft']]
    },'name')
    cursor+=glyph.width+3
  }
  return layers
}

export function sample(track,time,initial=0) {
  if (!track) return initial
  if(time <= track[0][0]) return track[0][1]
  for(let i=1;i<track.length;i++){
    const [end,to,ease='soft'] = track[i], [start,from] = track[i-1]
    if (time>end) continue
    if(from===to) return to
    const [x1,y1,x2,y2]=curves[ease]
    const cubic=(u,a,b)=>3*u*(1-u)*((1-u)*a+u*b)+u*u*u
    let lo=0,hi=1
    const ratio=(time-start)/(end-start)
    for(let n=0;n<25;n++){
      const m=(lo+hi)*.5
      if(cubic(m,x1,x2)<ratio) lo=m
      else hi=m
    }
    return from+(to-from)*cubic((lo+hi)*.5,y1,y2)
  }
  return track.at(-1)[1]
}
