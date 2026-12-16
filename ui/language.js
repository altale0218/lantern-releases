'use strict';
// Translate application copy only. Never scan the DOM for matching user content.
globalThis.LanternLanguage=(()=>{
 const codes=['zh-Hans','zh-Hant','en','ja','ko'];
 const labels=['简体中文','繁体中文','英语','日语','韩语'];
 const catalog=globalThis.LanternLexicon;
 let index=-1;
 function text(key){
  if(index<=0||!Object.hasOwn(catalog,key))return key;
  return catalog[key][index-1];
 }
 function select(code){
  const next=Math.max(0,codes.indexOf(code));
  if(next===index)return false;
  index=next;
  document.documentElement.lang=codes[index];
  document.title=text('闪传 Lantern')+' · '+text('局域网安全传输');
  try{localStorage.setItem('lantern.language',codes[index]);}catch{}
  return true;
 }
 function saved(){try{return localStorage.getItem('lantern.language');}catch{return null;}}
 return {text,select,saved,code:()=>codes[index],options:()=>codes.map((c,i)=>[c,text(labels[i])])};
})();
