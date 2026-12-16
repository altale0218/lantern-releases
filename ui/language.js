'use strict';
// Translate application copy only. Never scan the DOM for matching user content.
globalThis.LanternLanguage=(()=>{
 const codes=['zh-Hans','zh-Hant','en','ja','ko'];
 const labels=['简体中文','繁体中文','英语','日语','韩语'];
 const catalog=globalThis.LanternLexicon;
 // Short desktop labels and complete phrases for counts and file actions.
 const desktop={
  '拖入文件':['拖入檔案','Drop files here','ここにファイルをドロップ','여기에 파일 놓기'],
  '设备与传输':['裝置與傳輸','Devices & transfers','デバイスと転送','기기 및 전송'],
  '附近待配对':['附近未配對的裝置','Nearby devices','近くの未ペアリング端末','주변 미페어링 기기'],
  '已发现 · 连接时验证':['已找到 · 連線時驗證','Found · Verified on connection','検出済み · 接続時に認証','검색됨 · 연결 시 인증'],
  '下载文件夹':['下載資料夾','Downloads','ダウンロード','다운로드'],
  '按当前筛选汇总':['依目前篩選條件統計','Filtered total','絞り込み後の合計','현재 필터 기준 합계'],
  '含等待、暂停与保存':['含等候、暫停與儲存','Includes queued, paused and saving','待機・一時停止・保存を含む','대기, 일시 중지 및 저장 포함'],
  '秒':['秒','s','秒','초'],
  '分钟':['分鐘','min','分','분'],
  '发送至':['傳送至','To','送信先','받는 기기'],
  '接收自':['接收自','From','送信元','보낸 기기'],
  '接收来自':['接收來自','Accept files from','受信元','보낸 기기'],
  '的文件？':['的檔案？','?','からのファイルを受け取りますか？','에서 파일을 받으시겠습니까?'],
  '个文件':['個檔案','files','件のファイル','개 파일'],
  '个任务 ·':['個任務 ·','tasks ·','件 ·','개 작업 ·'],
  '台设备在线':['台裝置在線上','devices online','台がオンライン','대 온라인'],
  '台设备 ·':['台裝置 ·','devices ·','台 ·','대 ·'],
  '拖入窗口任意位置，再选择一个或多个发送对象。':['將檔案拖到視窗任意位置，再選擇一或多台接收裝置。','Drop files anywhere in the window, then choose one or more recipients.','ウィンドウ内にファイルをドロップし、送信先を選択します。','창에 파일을 놓고 받을 기기를 하나 이상 선택하세요.']
 };
 let index=-1;
 function text(key){
  if(index<=0)return key;
  if(Object.hasOwn(desktop,key))return desktop[key][index-1];
  if(!Object.hasOwn(catalog,key))return key;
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
