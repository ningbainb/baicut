// Geometric lowercase paths. The names have no system font dependency.
export const glyphs = {
  a:[88, "M75 27V83M75 55A30 30 0 1 0 15 55A30 30 0 1 0 75 55Z"],
  b:[88, "M14 -2V55A30 30 0 1 0 74 55A30 30 0 1 0 14 55Z"],
  c:[80, "M65 34A30 30 0 1 0 65 76"],
  g:[88, "M75 27V81C75 115 45 122 20 109M75 55A30 30 0 1 0 15 55A30 30 0 1 0 75 55Z"],
  i:[34, "M17 27V83"],
  n:[85, "M14 27V83M14 53C14 15 71 14 71 51V83"],
  t:[59, "M23 5V62Q23 86 46 83M7 28H44"],
  u:[85, "M14 27V58C14 94 71 94 71 58V27"]
}
export function lettering(text, weight=20, space=3) {
  let path="", x=0;
  for(const letter of text){
    if (letter==="t") x+=6;
    const [advance, d] = glyphs[letter];
    path += '<path transform="translate('+x+' 0)" d="'+d+'"/>';
    if(letter==="i") path+='<circle stroke="none" fill="#000" cx="'+(x+17)+'" cy="-4" r="'+(weight/2+1.2)+'"/>';
    x+=advance+space;
  }
  return {width:x-space, svg:'<g fill="none" stroke="#000" stroke-width="'+weight+'" stroke-linecap="round" stroke-linejoin="round">'+path+'</g>'}
}
