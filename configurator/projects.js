'use strict';

// Browser and desktop tools share the same project vocabulary and optimistic save queue.
const ProjectShelf = (() => {
  const byId=id=>document.getElementById(id);
  const newEl=(tag,cls,content)=>{
    const el=document.createElement(tag);
    el.className=cls;
    if (content!==undefined) el.textContent=content;
    return el;
  };
  function when(time) {
    if (!time) return '尚未打开';
    return new Date(time).toLocaleString('zh-CN',{month:'numeric',day:'numeric',hour:'2-digit',minute:'2-digit'});
  }
  function matches(p,scope) {
    if (p.archived!==(scope==='archived')) return false;
    switch (scope) {
      case 'pinned':return p.pinned;
      case 'new':return !p.draft && !p.installed && !p.policy && p.stage==='auto';
      case 'active':return p.stage==='auto' && (p.draft || p.installed || !!p.policy);
      case 'review':return p.alerts>0 || p.failures>0;
      case 'paused':case 'done':return p.stage===scope;
      default:return true;
    }
  }
  function filter(items,phrase,scope,sort) {
    const q=phrase.trim().toLowerCase();
    return items.filter(p=>matches(p,scope) && (!q ||
      [p.name,p.folder,p.note,p.engine,p.status].join(' ').toLowerCase().includes(q)))
    .sort((a,b)=>Number(b.pinned)-Number(a.pinned) ||
      (sort==='name'?0:sort==='alerts'?(b.alerts+b.failures)-(a.alerts+a.failures):b.updated-a.updated) ||
      a.name.localeCompare(b.name,'zh-CN') || a.folder.localeCompare(b.folder,'zh-CN'));
  }

  const icons={
    home:'M3 4h7v7H3zM14 4h7v5h-7zM3 15h7v5H3zM14 13h7v7h-7z',
    text:'M3 5h11M8.5 3v2M6 8c1.3 3 3.4 5.3 6.4 7M12 5c-1 6.2-4 10-9 12M12 21l4.5-11L21 21M14 17h5',
    game:'M8 7l-3 1-3 10q1 4 4 1l3-3h6l3 3q3 3 4-1L19 8l-3-1H8zM6 12h4M8 10v4M15 13h.1M18 11h.1',
    proof:'M4 5h12M4 10h9M4 15h5M13 20l2-5 6-6-3-3-6 6-2 5z',
    bridge:'M8 4v4m8-4v4M5 8h14v3a7 7 0 0 1-14 0zM12 18v3',
    logs:'M4 3h12l4 4v14H4zM8 9h4M8 13h8M8 17h6',
    model:'M3 7h8m5 0h5M3 17h3m5 0h10M16 7a2.5 2.5 0 1 1-5 0 2.5 2.5 0 0 1 5 0M11 17a2.5 2.5 0 1 1-5 0 2.5 2.5 0 0 1 5 0',
    dict:'M12 6Q8 3 2 5v14q6-2 10 1 4-3 10-1V5q-6-2-10 1v14',
    folder:'M3 19V5h7l2 3h9v11zM3 11h18',
    scan:'M3 9V5a2 2 0 0 1 2-2h4m6 0h4a2 2 0 0 1 2 2v4M3 15v4a2 2 0 0 0 2 2h4m6 0h4a2 2 0 0 0 2-2v-4M4 12h16',
    reload:'M20 9a8 8 0 1 0 0 6M20 4v5h-5',
    flag:'M12 8v5m0 3v.2M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0',
    check:'M8 12l3 3 5-6M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0',
    clock:'M12 7v5l3 2M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0',
    search:'M17 10a7 7 0 1 1-14 0 7 7 0 1 1 14 0m-2 5 6 6',
    down:'M9 5l7 7-7 7',
    star:'M12 3l2.7 5.7 6.3 1-4.5 4.5 1 6.4-5.5-3-5.5 3 1-6.4L3 9.7l6.3-1z',
    back:'M20 12H4l6-6M4 12l6 6',
    file:'M5 3h10l4 4v14H5zM15 3v5h4M10 11l-2 2 2 2m4-4 2 2-2 2',
    local:'M4 4h16v12H4zM8 20h8M12 16v4'
  };
  const icon=name=>`<svg class="stIcon" viewBox="0 0 24 24" aria-hidden="true"><path d="${icons[name]}"/></svg>`;

  // Keep the original controls and their event handlers for keyboard shortcuts and imports.
  function install(family,desktop=true) {
    const rpg=family==='rpg', $=byId;
    const header=document.querySelector('header'), nav=header.querySelector('nav');
    const sidebar=newEl('aside','studioNav'), top=newEl('div','studioTop');
    document.body.classList.add('studio',family+'Studio');
    sidebar.innerHTML=`<div class="stBrand"><svg aria-hidden="true" viewBox="0 0 32 32">
      <path fill="#61d5c2" d="M2 4h22v15H12l-6 6v-6H2z"/><path fill="#f1fffe" d="M13 12h17v13h-3v5l-6-5h-8z"/>
      <path stroke="#1d776f" stroke-width="2" d="M16 17h11m-11 4h7"/></svg>
      <span>${rpg?'RPG Maker':'Sakura'}<small>${rpg?'翻译工作台':'Unity 翻译工作台'}</small></span></div>`;
    top.innerHTML=`<div class="stTrail"><span>${rpg?'RPG Maker':'Sakura Translator'}</span>${icon('down')}<strong id="studioSection"></strong></div>
      <div id="studioTools"></div>`;
    header.before(sidebar,top);
    sidebar.append(nav);
    sidebar.insertAdjacentHTML('beforeend',`<div class="stLocal">${icon('local')}<span>${desktop?'本机工作区':'离线配置模式'}</span></div>`);
    if (rpg) $('studioTools').append(document.querySelector('.bar'));
    else for (const name of ['game','config','proof','logs']) $('studioTools').append($(name+'Tools'));
    const game=rpg?$('mtool'):nav.querySelector('[data-mode=game]');
    const links=[];
    function group(text) { nav.append(newEl('div','stGroup',text)); }
    function item(el,key,name) {
      el.innerHTML=icon(key)+'<span>'+name+'</span>';
      el.title=name;el.setAttribute('aria-label',name);
      nav.append(el);links.push(el);
      if (el.id!=='projectOpen') el.addEventListener('click',()=>page(el));
    }
    group('工作空间');
    if (desktop) item($('projectOpen'),'home','工程库');
    if (rpg) {
      item(game,'text','游戏翻译');
      item($('bridge'),'bridge','Translator++');
      group('设置');
      item($('settings'),'model','模型接口');
    } else {
      const mode=name=>nav.querySelector('[data-mode='+name+']');
      if (desktop) item(game,'game','游戏接入');
      item(mode('proof'),'proof','译文校对');
      item(mode('logs'),'logs','日志诊断');
      group('设置');
      item(mode('connection'),'model','模型接口');
      item(mode('config'),'dict','策略与词表');
    }
    header.remove();
    function page(el) {
      if (!el) return;
      const catalog=el.id==='projectOpen';
      if ($('projectShelf')) $('projectShelf').hidden=!catalog;
      document.body.classList.toggle('catalogMode',catalog);
      document.body.dataset.section=el.dataset.mode || el.id;
      $('studioSection').textContent=el.title;
      for (const other of links) {
        if (other===el) other.setAttribute('aria-current','page');
        else other.removeAttribute('aria-current');
      }
      window.scrollTo(0,0);
    }
    function sync() {
      if (!document.body.classList.contains('catalogMode')) page(links.find(el=>el.getAttribute('aria-pressed')==='true'));
    }
    // Observe programmatic navigation (return from settings, read a game's cache, etc.).
    const observer=new MutationObserver(changes=>{
      if (changes.some(m=>m.oldValue!==m.target.getAttribute('aria-pressed'))) sync();
    });
    observer.observe(nav,{subtree:true,attributes:true,attributeFilter:['aria-pressed'],attributeOldValue:true});
    sync();
    return {catalog:()=>page($('projectOpen')),game:()=>game.click()};
  }

  function create({family,call,openProject,scan}) {
    const rpg=family==='rpg', shell=install(family), $=byId;
    const sheet=newEl('main','projectSheet'),bar=$('projectBar');
    bar.classList.add('projectBar',family);
    sheet.id='projectShelf';
    sheet.hidden=true;
    sheet.setAttribute('aria-labelledby','pcTitle');
    sheet.innerHTML=`<div class="pcTop"><h1 id="pcTitle">工程库</h1>
      <div class="pcTools"><button id="pcImport">${icon('file')}${rpg?'打开 JSON':'导入 INI'}</button><button id="pcSingle">${icon('folder')}选择游戏目录</button>
      <button id="pcScan" class="primary">${icon('scan')}扫描游戏库</button></div></div>
      <div id="pcTotals"></div>
      <div id="pcError" role="alert" hidden></div><div id="pcNotice" role="status" hidden></div>
      <div class="pcGrid">
        <section id="pcBoard" aria-label="工程列表">
          <div class="pcTools pcFilters">
            <div class="pcQuery">${icon('search')}<input id="pcSearch" type="search" placeholder="搜索游戏、目录或备注" aria-label="搜索工程"></div>
            <select id="pcScope" aria-label="筛选工程">
              <option value="all">全部工程</option><option value="pinned">已置顶</option>
              <option value="new">待开始</option><option value="active">进行中</option>
              <option value="review">待复核或失败</option><option value="paused">已暂停</option>
              <option value="done">已完成</option><option value="archived">已归档</option>
            </select>
            <select id="pcOrder" aria-label="工程排序"><option value="recent">最近更新</option><option value="name">游戏名称</option><option value="alerts">待复核优先</option></select>
            <button id="pcReload" title="刷新工程库" aria-label="刷新工程库">${icon('reload')}</button>
          </div>
          <div class="pcTable" role="table" aria-label="游戏工程">
            <div id="pcHead" class="pcRow" role="row"><span role="columnheader">游戏名称</span><span role="columnheader">状态</span>
            <span role="columnheader">${rpg?'翻译进度':'缓存校对'}</span><span role="columnheader">最近更新</span><span role="columnheader">操作</span></div>
            <div id="pcList" role="rowgroup"></div>
          </div>
          <div id="pcEmpty" hidden><div id="pcArt"></div><h2></h2><p></p>
            <div class="pcTools"><button id="pcGetStarted" class="primary">扫描游戏库</button><button id="pcExample">${rpg?'查看翻译示例':'打开校对示例'}</button></div></div>
          <div class="pcTools pcCount"><span id="pcCount"></span><button id="pcMore" hidden>显示更多</button></div>
        </section>
        <aside id="pcEditor" hidden>
          <div class="pcInspector"><h2>工程详情</h2><span id="pcDirty" role="status"></span></div>
          <div id="pcDetails"></div>
          <label>工程状态<select id="pcStage"><option value="auto">自动跟随进度</option><option value="paused">已暂停</option><option value="done">已完成</option></select></label>
          <label>工程备注<textarea rows="3" id="pcNote" maxlength="500" placeholder="记录章节、专名或下次要做的事"></textarea></label>
          <div class="pcTools pcFlags"><label><input type="checkbox" id="pcPin">置顶工程</label>
          <label title="保留进度，随时可以恢复"><input type="checkbox" id="pcArchive">归档</label></div>
          <div class="pcTools"><button id="pcRevert">撤销修改</button><button id="pcApply">保存信息</button></div>
          <button class="primary" id="pcContinue"></button>
        </aside>
      </div>
      <div id="pcFoot"></div>`;
    document.body.append(sheet);
    bar.innerHTML=`<div class="pcCurrent"><b id="pcName"></b><small id="pcInfo"></small><span id="pcSaved" role="status"></span></div>
      <div class="pcTools"><button id="pcEarlier" hidden>复用上版译文</button><button id="pcSources" hidden>切换来源</button>
      <button id="pcCommit" hidden>保存工程</button><button id="pcEdit">工程信息</button><button id="pcOpen">工程库</button></div>`;
    $('pcFoot').textContent=rpg?'按最近使用的文本来源统计。译文更改自动保存在本机，写入补丁前请单独导出。':
      '校对进度按最近读取的译文缓存统计。游戏运行时可能新增对白，校对补丁需单独导出。';
    let current,items=[],limit=60,editing,request=0,saving=false;
    const drafts=new Map();
    const count=n=>n.toLocaleString('zh-CN');
    function set(p) {
      current=p;bar.hidden=!p;
      $('pcName').textContent=p?p.name:'';
      $('pcInfo').textContent=p?p.status+' · '+p.description+(p.note?' · '+p.note:''):'';
      if (!p) status('');
      if (p && !sheet.hidden) {
        items=items.map(item=>item.id===p.id && item.meta<=p.meta?p:item);
        draw();
      }
    }
    function status(text,problem=false) {
      $('pcSaved').classList.toggle('pcProblem',problem);
      $('pcSaved').textContent=text;
    }
    function error(text) {
      $('pcError').textContent=text; $('pcError').hidden=!text;
    }
    function notice(text) {
      $('pcNotice').textContent=text; $('pcNotice').hidden=!text;
    }
    function button(text,cls,fn) {
      const el=newEl('button',cls,text);
      el.type='button';el.onclick=fn;
      return el;
    }
    function stats(p) {
      const box=newEl('div','pcStats');
      if (p.total) {
        const percent=Math.floor(p.done*100/p.total);
        const progress=newEl('progress','');
        progress.max=p.total;progress.value=p.done;
        progress.setAttribute('aria-label',rpg?'可译条目进度':'当前缓存校对进度');
        box.append(newEl('small','',count(p.done)+' / '+count(p.total)),progress);
        box.title=p.description+' · '+percent+'%';
      } else box.append(newEl('small','',rpg?'等待提取':'未读取缓存'));
      return box;
    }
    function refreshEditor() {
      const modified=drafts.has(editing?.id);
      $('pcDirty').textContent=modified?'未保存':'';
      $('pcApply').disabled=$('pcRevert').disabled=saving || !modified;
      for (const id of ['pcStage','pcNote','pcPin','pcArchive']) $(id).disabled=saving;
    }
    function inspect(p,reset=false) {
      const prev=editing;editing=p;
      $('pcEditor').hidden=!p;
      if (!p) return;
      const title=newEl('b','',p.name);
      const location=newEl('small','pcPath',[p.folder,p.name].filter(Boolean).join(' / '));
      const detail=newEl('dl','pcFacts');
      const fact=(name,val)=>detail.append(newEl('dt','',name),newEl('dd','',val));
      fact('引擎',p.engine);
      if (rpg && p.slot) fact('来源',p.slot==='native'?'MV / MZ 原始数据':p.slot);
      fact(rpg?'翻译':'缓存',p.description+(p.total?' · '+Math.floor(p.done*100/p.total)+'%':''));
      fact('最近打开',when(p.opened));
      if (p.exported) fact('上次导出',when(p.exported));
      $('pcDetails').replaceChildren(title,location,detail);
      if (reset || prev?.id!==p.id || !drafts.has(p.id)) {
        const v=drafts.get(p.id) || p;
        $('pcStage').value=v.stage;$('pcNote').value=v.note;
        $('pcPin').checked=v.pinned;$('pcArchive').checked=v.archived;
      }
      $('pcStage').title='只用于整理工程。暂停标记不会停止运行中的翻译任务。';
      $('pcContinue').textContent=p.archived?'恢复工程':p.draft?'继续工作':'打开工程';
      refreshEditor();
    }
    function change() {
      if (!editing) return;
      const patch={stage:$('pcStage').value,note:$('pcNote').value,pinned:$('pcPin').checked,archived:$('pcArchive').checked};
      if (Object.keys(patch).every(k=>patch[k]===editing[k])) drafts.delete(editing.id);
      else drafts.set(editing.id,{...patch,meta:drafts.get(editing.id)?.meta ?? editing.meta});
      $('pcCount').textContent=$('pcCount').textContent.split(' · ')[0]+(drafts.size?' · '+drafts.size+' 份信息未保存':'');
      refreshEditor();
    }
    function select(p) {
      for (const row of $('pcList').children) {
        const on=row.dataset.id===p.id;
        row.classList.toggle('selected',on);
        row.querySelector('.pcName').setAttribute('aria-pressed',on);
      }
      inspect(p);
    }
    function proceed(p) {
      if (!p || saving) return;
      if (p.archived) return update(p,{archived:false});
      shell.game();openProject(p);
    }
    function renderRow(p) {
      const row=newEl('div','pcRow');
      row.setAttribute('role','row');row.dataset.id=p.id;
      function cell(el) {
        const wrapper=newEl('div','pcCell');
        wrapper.setAttribute('role','cell');wrapper.append(el);row.append(wrapper);
      }
      const name=button('','pcName',()=>select(p));
      const head=newEl('span','');
      if (p.pinned) head.innerHTML=icon('star');
      head.append(newEl('b','',p.name));
      name.title=[p.folder,p.name,p.note].filter(Boolean).join(' / ');
      name.append(head,newEl('small','',[p.engine,p.folder].filter(Boolean).join(' · ')));
      if (p.note) name.append(newEl('small','pcMemo',p.note));
      cell(name);
      const state=newEl('span','pcState',p.archived?'已归档':p.status);
      state.dataset.tone=p.archived || p.stage==='paused'?'idle':p.stage==='done'?'good':
        p.alerts || p.failures?'warn':p.total && p.done===p.total?'good':p.done || p.installed || p.policy?'live':'idle';
      const label=newEl('div','pcLabel');label.append(state);
      if (p.alerts || p.failures) label.append(newEl('small','pcWarning',
        [p.alerts?'复核 '+p.alerts:'',p.failures?'失败 '+p.failures:''].filter(Boolean).join(' · ')));
      cell(label);cell(stats(p));
      cell(newEl('small','pcTime',p.updated?when(p.updated):'尚未打开'));
      const action=button(p.archived?'恢复':p.draft?'继续':'打开','pcAction',()=>proceed(p));
      action.setAttribute('aria-label',action.textContent+' '+p.name);
      cell(action);
      row.onclick=e=>{if (!e.target.closest('button')) select(p);};
      return row;
    }
    function resetFilter(scope='all') {
      $('pcSearch').value='';$('pcScope').value=scope;limit=60;
    }
    function draw(target=editing?.id) {
      const result=filter(items,$('pcSearch').value,$('pcScope').value,$('pcOrder').value);
      const metrics=[['home','全部工程','all'],['clock','进行中','active'],['flag','待复核','review'],['check','已完成','done']];
      for (const [key,label,scope] of metrics) {
        let el=$('pcTotal-'+scope);
        if (!el) {
          el=button('','pcMetric',()=>{resetFilter(scope);draw();});
          el.id='pcTotal-'+scope;
          el.innerHTML=icon(key)+'<span><small>'+label+'</small><b></b></span>';
          $('pcTotals').append(el);
        }
        const amount=items.filter(item=>matches(item,scope)).length;
        el.querySelector('b').textContent=count(amount);
        el.setAttribute('aria-pressed',$('pcScope').value===scope);
      }
      const focus=result.findIndex(item=>item.id===target);
      if (focus>=limit) limit=focus+1;
      const visible=result.slice(0,limit);
      $('pcList').replaceChildren(...visible.map(renderRow));
      if (visible.length) select(visible[focus] || visible[0]);
      else inspect(null);
      $('pcEmpty').hidden=!!visible.length;
      $('pcHead').hidden=!visible.length;
      $('pcEmpty').querySelector('h2').textContent=items.length?'没有匹配的工程':'添加第一个翻译工程';
      $('pcEmpty').querySelector('p').textContent=items.length?'试试更改关键词或筛选条件。':
        '选择存放游戏的文件夹，自动识别'+(rpg?' RPG Maker 和 MTool':' Unity')+' 游戏。扫描不会启动游戏或修改文件。';
      $('pcGetStarted').textContent=items.length?'清除筛选':'扫描游戏库';
      $('pcExample').hidden=!!items.length;
      $('pcCount').textContent='共 '+count(result.length)+' 个工程'+(drafts.size?' · '+drafts.size+' 份信息未保存':'');
      $('pcMore').hidden=result.length<=limit;
    }
    async function update(item,patch) {
      if (saving) return;
      saving=true;refreshEditor();error('');notice('');
      ++request;
      try {
        const changed=await call('projects/edit',{id:item.id,meta:item.meta,...patch});
        items=items.map(p=>p.id===item.id?changed:p);
        drafts.delete(item.id);
        if (current?.id===changed.id) set(changed);
        if (item.archived && !changed.archived) resetFilter();
        draw(item.id);
        notice(changed.archived?'已归档，可在「已归档」中恢复。':item.archived?'已恢复工程。':'工程信息已保存。');
      } catch(e) { error(e.message); }
      finally { saving=false;refreshEditor(); }
    }
    async function open(manageCurrent=false) {
      const id=++request;
      shell.catalog();
      error('');notice('');$('pcReload').disabled=true;
      try {
        const result=await call('projects/list',{});
        if (id!==request || sheet.hidden) return;
        items=result;
        const item=items.find(p=>p.id===current?.id);
        if (item) {
          current=item;
          $('pcInfo').textContent=item.status+' · '+item.description+(item.note?' · '+item.note:'');
        }
        if (manageCurrent && item) resetFilter(item.archived?'archived':'all');
        draw(manageCurrent?item?.id:editing?.id);
        if (manageCurrent && item) {
          $('pcList').querySelector('.selected')?.scrollIntoView({block:'nearest'});
          $('pcNote').focus();
        }
      } catch(e) { error(e.message); }
      finally { $('pcReload').disabled=false; }
    }
    $('pcApply').onclick=()=>{
      const draft=drafts.get(editing?.id);
      if (!draft) return;
      if (draft.meta!==editing.meta && !confirm('其他窗口已修改此工程。用当前信息覆盖其他窗口的修改吗？')) return;
      update(editing,{...draft,meta:editing.meta});
    };
    $('pcRevert').onclick=()=>{
      drafts.delete(editing.id);error('');inspect(editing,true);draw();
    };
    $('pcContinue').onclick=()=>proceed(editing);
    $('pcMore').onclick=()=>{limit+=60;draw();};
    for (const id of ['pcSearch','pcScope','pcOrder']) $(id).oninput=()=>{limit=60;$('pcList').scrollTop=0;draw(null);};
    for (const id of ['pcStage','pcNote','pcPin','pcArchive']) $(id).oninput=change;
    $('pcScan').onclick=async()=>{
      const requestId=++request;
      $('pcScan').disabled=true;
      error('');notice('正在选择游戏库，请在系统窗口中选择文件夹…');
      try {
        const result=await scan();
        if (requestId!==request || sheet.hidden) return;
        notice('');
        if (!result) return;
        if (result.project_error) throw Error(result.project_error);
        const before=new Set(items.map(p=>p.id));
        const added=result.games.filter(p=>p.project && !before.has(p.project.id)).length;
        resetFilter();
        await open();
        const summary=['本次识别 '+result.games.length+' 款，新增 '+added+' 个工程'];
        if (result.other) summary.push('另有 '+result.other+' 款其他引擎游戏');
        if (result.skipped) summary.push('跳过 '+result.skipped+' 个不可读目录');
        if (result.limited) summary.push('达到扫描上限，请改选较小目录');
        notice(summary.join(' · '));
      } catch(e) { notice('');error(e.message); }
      finally { $('pcScan').disabled=false; }
    };
    $('pcImport').onclick=()=>{
      if (rpg) shell.game();
      else document.querySelector('[data-mode=connection]').click();
      $('open').click();
    };
    $('pcSingle').onclick=()=>{shell.game();$(rpg?'pickGame':'selectGame').click();};
    $('pcGetStarted').onclick=()=>{if (items.length){resetFilter();draw();} else $('pcScan').click();};
    $('pcExample').onclick=()=>{
      if (rpg) shell.game();
      else document.querySelector('[data-mode=proof]').click();
      $(rpg?'demo':'cacheSample').click();
    };
    $('projectOpen').onclick=$('pcOpen').onclick=$('pcReload').onclick=()=>open();
    $('pcEdit').onclick=()=>open(true);
    document.addEventListener('keydown',e=>{
      if (!(e.ctrlKey || e.metaKey) || e.altKey || e.shiftKey || document.querySelector('dialog[open]')) return;
      if (!sheet.hidden && e.key.toLowerCase()==='f') {
        e.preventDefault();$('pcSearch').focus();$('pcSearch').select();
      }
      if (e.key.toLowerCase()!=='s') return;
      if (!sheet.hidden && editing) {
        e.preventDefault();if (!$('pcApply').disabled) $('pcApply').click();
      } else if ($('pcCommit').getClientRects().length) {
        e.preventDefault();$('pcCommit').click();
      }
    });
    window.addEventListener('beforeunload',e=>{
      if (drafts.size) { e.preventDefault();e.returnValue=''; }
    });
    return {set,status,open,active:()=>current};
  }

  // One serial queue per text source. Coalesce typing, retain failed edits for retry and
  // never apply a late response to a different project.
  function autosave({call,collect,status,saved}) {
    let session;
    function bind(binding) {
      if (session) clearTimeout(session.timer);
      session=binding ? {ticket:binding.ticket,rev:binding.rev,rows:new Set(),dirty:false,options:false,exported:false} : null;
      status('');
    }
    function mark(rows=[],options=false,exported=false) {
      if (!session) return;
      for (const row of rows) session.rows.add(row);
      session.dirty=true;
      session.options ||= options;
      session.exported ||= exported;
      clearTimeout(session.timer);
      status('有更改，等待保存…');
      session.timer=setTimeout(()=>flush().catch(()=>{}),520);
    }
    async function flush() {
      const s=session;
      if (!s) return;
      clearTimeout(s.timer);
      if (s.pending) await s.pending;
      if (session!==s || !s.dirty) return;
      const rows=s.rows, options=s.options, exported=s.exported;
      s.rows=new Set();s.dirty=s.options=s.exported=false;
      status('正在保存工程…');
      s.pending=Promise.resolve().then(async()=>{
        try {
          if (s!==session) return;
          const payload=collect(rows,options);
          const out=await call('projects/save',{...payload,ticket:s.ticket,rev:s.rev,exported});
          if (session!==s) return;
          s.rev=out.rev;
          saved(out.project,!s.dirty);
          if (!s.dirty) status('已自动保存 · '+new Date().toLocaleTimeString('zh-CN',{hour12:false}));
        } catch(e) {
          if (s===session) {
            for (const row of rows) s.rows.add(row);
            s.dirty=true;s.options ||= options;s.exported ||= exported;
            status('保存失败 · '+e.message,true);
          }
          throw e;
        } finally { s.pending=null; }
      });
      await s.pending;
      if (s===session && s.dirty) await flush();
    }
    return {bind,mark,flush,pending:()=>!!(session?.dirty || session?.pending),
      ref:()=>session?{ticket:session.ticket,rev:session.rev}:null,
      revision:r=>{if (session && r.ticket===session.ticket) session.rev=r.rev;}};
  }
  return {filter,install,create,autosave};
})();
if (typeof module!=='undefined') module.exports=ProjectShelf;
