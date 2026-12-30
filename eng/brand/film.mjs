// Shared, finite 3.58 s clock. In each tuple the optional curve applies to the interval ending there.
// Coordinates use a 1920×1080 stage with the centre at (0,0). The native host supplies the landing.
import { lettering } from './lettering.mjs'

export const duration = 3.58
export const curves = {
  soft: [.34,0,.30,1], ease: [.18,.78,.19,1], coast: [.63,.02,.18,1],
  out: [.58,0,.87,.62], linear: [0,0,1,1]
}

export function makeLayers(icon) {
  const layers = []
  const add = (id, box, width, height, art, tracks, kind='') =>
    layers.push({id, box, width, height, art, tracks, kind})

  const author = lettering('ningbain',16,4), last = lettering('b',16), product = lettering('baicut',23,3)
  const x = .88 * (author.width + 4)/2
  add('signature','-8 -24 '+(author.width+16)+' 156', (author.width+16)*.88, 156*.88, author.svg, {
    opacity:[[0,0],[.045,0],[.32,1,'ease'],[.86,1],[1.12,0,'soft']],
    x:[[0,-40.48],[.79,-40.48],[1.31,-354,'coast']],
    y:[[0,40],[.45,6,'ease'],[.93,6],[1.25,-3,'out']]
  })
  add('last-b','-8 -24 104 156',104*.88,156*.88,last.svg,{
    opacity:[[0,0],[.12,0],[.38,1,'ease'],[1.09,1],[1.34,0]],
    x:[[0,x],[.86,x],[1.42,0,'coast']],
    y:[[0,42],[.48,6,'ease'],[.86,6],[1.4,-50,'soft']],
    angle:[[0,0],[.95,0],[1.39,-23]], scale:[[0,1],[.99,1],[1.4,.42]]
  })
  const arc = '<path d="M 2 262 A 260 260 0 1 1 466 423" stroke="#000" stroke-width="1.4" fill="none" stroke-linecap="round"/>'
  for(let i=0;i<2;i++){
    const t=1.15+i*.095
    add('orbit'+i,'0 0 524 524',530+i*62,530+i*62,arc,{
      scale:[[0,.06],[t,.06],[t+1,1.1]],angle:[[0,-110],[t,-110],[t+1,76,'soft']],
      opacity:[[0,0],[t,0],[t+.18,.23-i*.09],[t+1,0]],y:[[0,-50]]
    })
  }

  const [,start,paths] = icon.match(/(<g id="mark"[^>]*>)([\s\S]*?)<\/g>/)
  const mark = start+paths+'</g>'
  for(let i=3;i>=1;i--){
    const t=1.135+(3-i)*.052, startX=[0,21,42,83][i]
    add('paper'+i,'0 0 1024 1024',400,400,mark,{
      x:[[0,startX],[t,startX],[t+.35,-i*35,'ease'],[1.94,0]],
      y:[[0,-39],[t,-39],[t+.35,-50+i*13,'ease'],[1.94,-50]],
      angle:[[0,-43],[t,-43],[t+.36,-4.5*i,'ease'],[1.94,0]],
      scale:[[0,.09],[t,.09],[t+.45,1-i*.034,'ease'],[1.94,1]],
      opacity:[[0,0],[t,0],[t+.17,[0,.44,.22,.105][i],'ease'],[1.61,[0,.44,.22,.105][i]],[1.96,0]]
    })
  }
  // Split the master SVG at the ink crossing. The three paths overlap by two units
  // there, preventing subpixel seams when motion settles.
  for (const [i,id] of ['upper','fold','lower'].entries()){
    const piece=paths.match(new RegExp('<path id="'+id+'"[^>]+/>'))[0]
    const t=1.17+i*.061
    add(id,'0 0 1024 1024',400,400,start+piece+'</g>',{
      x:[[0,30],[t,30],[1.83+i*.06,0,'ease']],
      y:[[0,-50+(i-1)*100],[t,-50+(i-1)*100],[t+.47,-50-(i-1)*5,'ease'],[2.03,-50]],
      angle:[[0,[-34,-14,31][i]],[t,[-34,-14,31][i]],[t+.46,[2,-1.5,-2][i],'ease'],[2.03,0]],
      scale:[[0,.08],[t,.08],[t+.45,1.03,'ease'],[2.03,1]],
      opacity:[[0,0],[t,0],[t+.16,1,'ease']]
    },'mark')
  }
  add('baicut','-6 -24 '+(product.width+12)+' 132',(product.width+12)*.554,132*.554,product.svg,{
    y:[[0,178],[1.63,178],[2.18,153,'ease']],
    opacity:[[0,0],[1.63,0],[2.07,1,'ease']]
  },'name')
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
