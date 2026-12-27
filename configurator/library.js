'use strict';

// The native selector grants one directory. A web page can select only its opaque ticket and a row.
const GameLibrary = (() => {
  function create({engine,scan,select,individual}) {
    const $=id=>document.getElementById(id);
    let current=null, busy=false, limit=60;
    const dlg=$('gameLibrary'), search=$('libSearch'), list=$('libList');
    const empty='最多检查下三层子目录。识别后自动登记到本机工程库，不启动游戏或改写游戏文件。';
    function render() {
      const filter=search.value.trim().toLowerCase();
      const games=current?.games || [];
      let matched=0;
      list.replaceChildren();
      games.forEach(({name,folder,engine,project},index)=>{
        if (!(name+' '+folder+' '+engine).toLowerCase().includes(filter)) return;
        if (++matched>limit) return;
        const button=document.createElement('button'), title=document.createElement('span');
        const family=document.createElement('b'), path=document.createElement('small');
        title.textContent=name;
        path.textContent=[folder,project?.archived?'已归档':'',project?.description].filter(Boolean).join(' · ');
        if (path.textContent) title.append(path);
        family.textContent=engine;
        button.type='button';
        button.append(title,family);
        button.onclick=()=>{
          if (busy) return;
          dlg.close();
          select({library:current.ticket,index});
        };
        list.append(button);
      });
      $('libMore').hidden=matched<=limit;
      if (current) {
        const info=[current.name+' · 找到 '+games.length+' 款'+(filter?' · 匹配 '+matched+' 款':'')];
        if (current.other) info.push('另有 '+current.other+' 个'+(engine==='unity'?' RPG Maker / MTool':' Unity')+' 目录');
        if (current.skipped) info.push('跳过 '+current.skipped+' 个不可读目录');
        if (current.limited) info.push('已到扫描上限，请改选较小目录');
        info.push(current.project_error || '已同步工程库');
        $('libCount').textContent=info.join(' · ');
      }
      $('libEmpty').hidden=!!matched;
      $('libEmpty').textContent=filter?'没有匹配结果。试试其他关键词。':'未找到支持的游戏。可以改选目录，或直接选择单款游戏。';
    }
    async function read() {
      const doc=await scan();
      if (doc) {
        current=doc;search.value='';limit=60;
        $('libraryOpen').textContent='游戏库 · '+doc.games.length;
      }
      return doc;
    }
    async function rescan() {
      if (busy) return;
      busy=true;
      const controls=['libRescan','libMore','libSearch','libSingle'];
      controls.forEach(id=>$(id).disabled=true);
      list.inert=true;
      $('libCount').textContent='请选择游戏库所在的文件夹…';
      try {
        await read();
        if (current) render();
        else dlg.close();
      } catch(e) {
        $('libCount').textContent=e.message;
      } finally {
        controls.forEach(id=>$(id).disabled=false);
        list.inert=false;
        busy=false;
        if (dlg.open) search.focus();
      }
    }
    function open() {
      if (busy || dlg.open) return;
      $('libTip').textContent=empty;
      dlg.showModal();
      if (!current) rescan();
      else { render(); search.focus(); }
    }
    search.oninput=()=>{limit=60;render();};
    $('libMore').onclick=()=>{limit+=60;render();};
    $('libRescan').onclick=rescan;
    $('libClose').onclick=()=>dlg.close();
    $('libSingle').onclick=()=>{dlg.close();individual();};
    $('libraryOpen').onclick=open;
    return {open,read,hasSelection:()=>!!current,rescan:()=>{current=null;open();}};
  }
  return {create};
})();
