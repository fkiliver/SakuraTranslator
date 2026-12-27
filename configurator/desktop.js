'use strict';

(() => {
  const $ = byId;
  const nav = name => document.querySelector('[data-mode="'+name+'"]');
  let token = '';
  if (location.protocol==='http:' && location.hostname==='127.0.0.1') {
    token = location.hash.slice(1);
    try {
      if (token) sessionStorage.setItem('sakura-session',token);
      else token=sessionStorage.getItem('sakura-session');
    } catch { /* no persistent storage required */ }
  }
  const desktop=!!token;
  const go = name => { nav(name).click(); window.scrollTo(0,0); };
  const story = () => {
    $('HistoryMode').value='Story';
    $('HistorySize').value='6';
    $('HistoryChars').value='1536';
    $('MaxConcurrency').value='1';
    $('editor').dispatchEvent(new Event('input'));
  };
  $('longStory').onclick=story;
  $('quickSakura').onclick=()=>{
    $('profile').value='Sakura:2.0beta1';
    $('ApiProtocol').value='ChatCompletions';
    $('Endpoint').value=Ini.switchProtocol($('Endpoint').value,'ChatCompletions');
    $('ApiModel').value='sakura-14b-qwen3-v2.0beta1';
    $('TemperatureOverride').value='0.1';
    $('TopPOverride').value='0.3';
    $('connection').dispatchEvent(new Event('input'));
  };
  $('modelDone').textContent=desktop?'返回游戏接入 →':'继续设置翻译策略 →';
  $('modelDone').onclick=()=>{
    if (update()) go(desktop?'game':'config');
  };
  if (!desktop) { ProjectShelf.install('unity',false); return; }

  history.replaceState(null,'',location.pathname);
  nav('game').hidden=false;
  $('probePanel').hidden=$('modelList').hidden=false;
  $('toModel').onclick=()=>go('connection');
  $('toPolicy').onclick=()=>go('config');
  let game, approval, preparedSettings, installPath, undo, pending=false, epoch=0;
  let result='', tested='', changed=false, selectedBefore=false;
  const info=(id,text)=>{ $(id).textContent=text; };
  const status=(text,success=false)=>{
    info('deployStatus',text);
    $('deployStatus').classList.toggle('ok',success);
  };
  async function call(route, data) {
    const res=await fetch('/api/'+route,{method:'POST',
      headers:{'Content-Type':'application/json','X-Sakura-Session':token},body:JSON.stringify(data)});
    const body=await res.json();
    if (!res.ok) throw Error(body.detail || '操作未完成。');
    return body;
  }
  function probeData() {
    return {endpoint:modelAddress(),protocol:$('ApiProtocol').value,model:$('ApiModel').value.trim(),
      profile:$('profile').value,temperature:$('TemperatureOverride').valueAsNumber || ($('TemperatureOverride').value===''?null:0),
      top_p:$('TopPOverride').valueAsNumber || ($('TopPOverride').value===''?null:0),
      limit:$('StaticMaxTokens').valueAsNumber,timeout:$('RequestTimeoutSeconds').valueAsNumber,
      key:$('UseApiKey').checked?$('probeKey').value:''};
  }
  function invalidate() {
    approval=preparedSettings=installPath=null;
    $('applyGame').hidden=true;
    $('fileChanges').hidden=true;
    $('installSummary').hidden=true;
    $('changes').replaceChildren();
  }
  function refresh() {
    $('keyRow').hidden=!$('UseApiKey').checked;
    const args=probeData();
    let server='地址未填写';
    try { server=new URL(args.endpoint).host || server; } catch { /* edit before testing */ }
    info('gameModel',(args.model || '未设置模型')+' · '+server);
    const match = tested && tested===JSON.stringify(args);
    for (const id of ['probeResult','gameProbe']) {
      info(id,match?result:id==='probeResult'?'只发送「こんにちは」，不附带游戏文本。':'尚未测试 · 可先验证模型是否可用。');
      $(id).classList.toggle('ok',!!match);
    }
    if (approval) {
      try { if (JSON.stringify(values())===preparedSettings) return; } catch { /* stale */ }
      invalidate();
      status('设置已改变，请重新准备安装。');
    }
  }
  function resetTest() {
    ++epoch; result=tested='';
    for (const id of ['testConnection','gameTest','modelList']) $(id).disabled=false;
    $('modelPick').hidden=true;
    refresh();
  }
  for (const id of ['connection','editor']) $(id).addEventListener('input',()=>{
    changed=true;
    if (id==='connection') resetTest();
    else refresh();
  });
  $('modelOptions').onchange=()=>{
    if ($('modelOptions').value) {
      $('ApiModel').value=$('modelOptions').value;
      changed=true; update(); refresh();
    }
  };
  $('UseApiKey').addEventListener('change',()=>{ $('probeKey').value=''; resetTest(); });
  $('Endpoint').addEventListener('input',()=>{ $('probeKey').value=''; });
  async function probe(listing) {
    const args=probeData(), id=++epoch;
    const buttons=['testConnection','gameTest','modelList'];
    try {
      if ($('UseApiKey').checked && !args.key)
        throw Error('请在模型接口页填写临时测试密钥。助手不会读取游戏使用的环境变量。');
      if (Ini.endpointHint(args.endpoint,args.protocol)) throw Error('请核对上游地址和协议。');
      for (const name of buttons) $(name).disabled=true;
      for (const name of ['probeResult','gameProbe']) info(name,listing?'正在读取模型列表…':'正在请求示例译文…');
      const res=await call(listing?'models':'test',args);
      if (id!==epoch) return;
      if (listing) {
        $('modelOptions').replaceChildren(new Option('选择模型 · 共 '+res.models.length+' 个',''),
          ...res.models.map(m=>new Option(m,m)));
        $('modelPick').hidden=false;
      } else {
        result='已收到译文 · '+res.translation;
        tested=JSON.stringify(args);
      }
      refresh();
    } catch(e) {
      if (id!==epoch) return;
      result=tested=''; refresh();
      for (const name of ['probeResult','gameProbe']) info(name,e.message);
    } finally { if (id===epoch) for (const name of buttons) $(name).disabled=false; }
  }
  $('testConnection').onclick=$('gameTest').onclick=()=>probe(false);
  $('modelList').onclick=()=>probe(true);
  nav('game').addEventListener('click',refresh);
  $('file').addEventListener('change',()=>{ $('probeKey').value=''; resetTest(); });
  $('modelFile').addEventListener('change',()=>{ $('probeKey').value=''; resetTest(); });
  function facts(key,value) {
    const dt=document.createElement('dt'),dd=document.createElement('dd');
    dt.textContent=key;dd.textContent=value;$('gameFacts').append(dt,dd);
  }
  function describe() {
    $('gameInfo').hidden=false;
    info('gameTitle',game.name+' · '+game.runtime+' · '+game.arch);
    info('gameStatus','目录已识别。'+(game.ini?'已读取现有 INI。':'将创建新的翻译配置。'));
    info('selectGame','选择其他目录');
    $('gameFacts').replaceChildren();
    facts('目录',game.directory);
    facts('加载器',game.loader);
    facts('插件',game.plugin);
    facts('配置',game.config);
    const missing=game.missing_bootstrap;
    $('bootstrapWarning').hidden=!missing.length;
    info('bootstrapWarning',missing.length?'发现 BepInEx 核心，但未找到 '+missing.join('、')+
      '。助手会保留原加载方式。若未使用自定义启动器，请先确认 BepInEx 能加载。':'');
    $('gameOutputs').hidden=!game.installed && !game.ini && !game.project?.draft;
    $('readGameLog').hidden=game.loader!=='BepInEx';
    info('readStatus','点击后读取默认位置的文件，仅在本机分析。');
    info('planTitle',game.installed?'更新翻译插件':'安装预览');
    info('planText',game.packages.length?'准备安装时会先读取或下载下列官方依赖并校验，确认后才会写入游戏。':
      '使用现有 '+game.loader+' 与 XUnity。只处理所选游戏的 Sakura 插件和翻译配置。');
    $('packages').replaceChildren();
    for (const pkg of game.packages) {
      const div=document.createElement('div'),url=document.createElement('a'),size=document.createElement('p');
      url.href=pkg.url; url.textContent=pkg.title+' ↗';url.target='_blank';url.rel='noopener noreferrer';
      size.textContent=(pkg.local?'本地包':'下载')+' · '+(pkg.size/1048576).toFixed(1)+' MiB · '+new URL(pkg.url).hostname;
      div.append(url,size);$('packages').append(div);
    }
    info('planHint','请先关掉游戏。安装会启用 SakuraTranslate 和日译中，更新前备份原配置与插件。'+
      (game.packages.some(p=>p.title.includes('BE 794'))?'此游戏需使用 BepInEx 6 测试构建，首次启动可能较慢。':''));
    refresh();
  }
  async function run(action) {
    if (pending) return;
    pending=true;
    const controls=['selectGame','libraryOpen','prepare','undoGame','applyGame','readGameCache','readGameLog'];
    for (const id of controls) $(id).disabled=true;
    try { await action(); }
    catch(e) { status(e.message); }
    finally {
      pending=false;
      for (const id of controls) $(id).disabled=false;
      $('prepare').disabled=!game;
    }
  }
  async function choose(startup=false,entry={}) {
    const switching=selectedBefore || !!fileName;
    await journal.flush();
    if (!startup && !GameReview.canSwitch()) return;
    if (!startup && switching && (changed || $('rows').children.length) &&
        !confirm('将按所选游戏重新载入翻译策略和词表。请先导出尚未保存的修改。继续吗？')) return;
    const selected=await call('select',{startup,...entry});
    if (!selected) return;
    GameReview.clear();
    projectsUI.set(null);policyFor(null);
    const keep=$('reuseModel').checked && $('profile').selectedOptions[0]?.dataset.custom!=='true';
    const model=keep ? [...document.querySelectorAll('#connection [form="editor"]')]
      .filter(el=>el.id!=='UseApiKey').map(el=>[el,el.value]) : [];
    invalidate();game=null;
    undo=selected.undo;
    $('undoGame').hidden=!undo;
    if (undo) info('undoGame','撤销 '+selected.name+' 上次安装 · '+selected.restored_files+' 份文件');
    $('gameInfo').hidden=true;
    $('probeKey').value='';
    const configured=selected.ini && Ini.read(selected.ini).has('sakura');
    if (configured) {
      load(selected.ini,selected.config.split('/').pop());
    } else {
      if (switching) {
        $('editor').reset(); $('rows').replaceChildren();
        $('profile').querySelector('[data-custom]')?.remove();
      }
      original=selected.ini;
      fileName=original?selected.config.split('/').pop():'';
      $('loader').value=selected.config.split('/').pop();
    }
    if (keep && (switching || configured)) {
      for (const [field,value] of model) field.value=value;
      $('UseApiKey').checked=false;
    }
    selectedBefore=true; changed=false; game=selected;
    update();
    if (tested!==JSON.stringify(probeData())) resetTest();
    describe();
    projectsUI.set(selected.project);policyFor(selected.project);
    projectsUI.status(selected.project?.draft?'校对进度已保留，读取译文缓存后自动恢复。':'仅在本机记录工程进度');
    info('readGameCache',selected.project?.draft?'继续校对缓存':'校对该游戏译文');
    if (selected.project_error) { status(selected.project_error); return; }
    status(keep && (switching || configured)?'已沿用模型和参数。密钥选项已关闭，如需使用请单独开启。':
      configured?'已载入这款游戏自己的模型、翻译策略和词表，请核对服务地址。':'');
    if (selected.project?.draft && (startup || entry.project)) await readOutput('cache');
  }
  $('selectGame').onclick=()=>run(()=>choose());
  async function readOutput(kind) {
      const ticket=game?.ticket || undo;
      if (!ticket) return;
      info('readStatus','正在本机读取…');
      try {
        await journal.flush();
        const doc=await call('game-output',{ticket,kind});
        if (nav('game').getAttribute('aria-pressed')==='true') {
          GameReview.open(kind,doc);
          window.scrollTo(0,0);
        }
        info('readStatus',doc.project_error || '已读取 '+doc.file);
      } catch(e) { info('readStatus',e.message); }
  }
  for (const [id,kind] of [['readGameCache','cache'],['readGameLog','log']]) {
    $(id).onclick=()=>run(()=>readOutput(kind));
  }
  const library=GameLibrary.create({
    engine:'unity',scan:()=>call('library',{}),
    select:entry=>run(()=>choose(false,entry)),individual:()=>run(()=>choose())
  });
  const projectsUI=ProjectShelf.create({
    family:'unity',call,
    openProject:item=>{go('game');run(()=>choose(false,{project:item.id}));},
    scan:()=>library.read()
  });
  const journal=ProjectShelf.autosave({
    call,collect:GameReview.changes,status:projectsUI.status,saved:p=>projectsUI.set(p)
  });
  GameReview.track(journal);
  const policyNumbers=['HistorySize','HistoryChars','HistoryTimeoutSeconds'];
  const policyFlags=['ProtectGameText','FixDegeneration','EnableShortDelay','DisableSpamChecks','Debug'];
  let policyRev=0;
  function policyFor(item) {
    policyRev=item?.policy || 0;
    $('policyTools').hidden=!item;
    $('loadStrategy').disabled=!policyRev;
    if (item) {
      info('policyTitle',item.name+' · 工程策略');
      info('policyStatus',policyRev?'本机有已保存的策略和词表。载入后可在右侧核对。':'只保存翻译策略和术语表，不包含模型地址、密钥或完整 INI。');
    }
  }
  function captureStrategy() {
    const options={
      HistoryMode:$('HistoryMode').value,DictMode:$('DictMode').value,
      Dict:JSON.parse(glossaryJson() || '{}'),
      KeepOriginal:Ini.keepLabels(Ini.keepJson($('keepLabels').value)),
      ComponentMode:$('componentMode').value,
      ImageButtonLabels:JSON.parse(Ini.buttonJson($('buttonLabels').value) || '{}')
    };
    for (const id of policyNumbers) {
      if (!$(id).validity.valid) throw Error('请先检查剧情上下文的数字范围。');
      options[id]=Number($(id).value);
    }
    for (const id of policyFlags) options[id]=$(id).checked;
    return options;
  }
  async function strategy(save) {
    const ticket=game?.ticket || undo;
    if (!ticket || pending || !projectsUI.active()) return;
    pending=true;
    $('saveStrategy').disabled=$('loadStrategy').disabled=true;
    try {
      if (save) {
        const options=captureStrategy();
        const out=await call('projects/strategy/save',{ticket,rev:policyRev,options});
        projectsUI.set(out.project);
        policyFor(out.project);
        info('policyStatus','已保存到本机工程，游戏配置未改动。接入时请先核对安装预览。');
      } else {
        const out=await call('projects/strategy',{ticket});
        if (!out.options) throw Error('本机还没有保存过这个工程的策略。');
        const options=out.options;
        const terms=parseTerms(JSON.stringify(options.Dict));
        const labels=Ini.keepLabels(JSON.stringify(options.KeepOriginal));
        const buttons=Ini.buttonLines(JSON.stringify(options.ImageButtonLabels || {}));
        if (!confirm('载入「'+projectsUI.active().name+'」的工程策略和 '+terms.length+' 个词条？将替换页面中的翻译策略和术语表，模型连接不变。')) return;
        for (const id of [...policyNumbers,'HistoryMode','DictMode']) $(id).value=options[id];
        for (const id of policyFlags) $(id).checked=options[id];
        $('keepLabels').value=labels.join('\n');
        $('componentMode').value=options.ComponentMode || 'preserve';
        $('buttonLabels').value=buttons;
        $('componentOptions').open=!!buttons || $('componentMode').value!=='preserve';
        $('rows').replaceChildren();
        for (const term of terms) addTerm(...term);
        policyRev=out.rev;
        $('editor').dispatchEvent(new Event('input'));
        info('policyStatus','策略与 '+terms.length+' 个词条已载入，游戏配置未改动。');
      }
    } catch(e) { info('policyStatus',e.message); }
    finally {
      pending=false;
      $('saveStrategy').disabled=false;
      $('loadStrategy').disabled=!policyRev;
    }
  }
  $('saveStrategy').onclick=()=>strategy(true);
  $('loadStrategy').onclick=()=>strategy(false);
  $('pcCommit').onclick=()=>{if(journal.ref()){journal.mark();journal.flush().catch(()=>{});}};
  $('prepare').onclick=()=>run(async()=>{
    invalidate();
    if (!game || !update()) throw Error('请先核对模型和配置。');
    const all=values(), settings=all.Sakura, compatibility=$('componentMode').value;
    if (settings.ImageButtonLabels && game.runtime!=='Mono') throw Error('图片按钮标签仅支持 Mono，请先清空映射。');
    if (Ini.endpointHint(settings.Endpoint,settings.ApiProtocol)) throw Error('请核对模型地址和接口协议。');
    const snapshot=JSON.stringify(all);
    status('正在准备文件并检查版本，尚未修改游戏…');
    const plan=await call('prepare',{ticket:game.ticket,settings,compatibility});
    if (snapshot!==JSON.stringify(values())) throw Error('配置已变化，请重新准备安装。');
    if (!plan.changes.length) { status('插件与配置已是目标版本，无需写入。',true);return; }
    preparedSettings=snapshot;approval=plan.ticket;
    installPath=plan.target;
    let updates=0;
    for (const change of plan.changes) {
      if (change.action==='更新') updates++;
      const li=document.createElement('li');
      li.textContent=change.action+' · '+change.file;
      $('changes').append(li);
    }
    info('changesSummary','新增 '+(plan.changes.length-updates)+' 份 · 更新 '+updates+' 份');
    $('applyGame').hidden=$('fileChanges').hidden=false;
    const historyModes={Story:'长剧情',Smart:'智能剧情',Dialogue:'仅引号对白'};
    const history=Number(settings.HistorySize)?historyModes[settings.HistoryMode]+' · '+settings.HistorySize+' 句':'关闭';
    info('installSummary','将日文发往 '+new URL(settings.Endpoint).host+' · '+settings.ApiModel+
      '\n历史 '+history+' · 控制符保护 '+(settings.ProtectGameText==='True'?'开启':'关闭')+
      '\n文字组件 · '+$('componentMode').selectedOptions[0].textContent+
      ' · 图片按钮 '+Object.keys(JSON.parse(settings.ImageButtonLabels || '{}')).length+' 条'+
      (settings.UseApiKey==='True'?'\n游戏进程需设置 SAKURA_API_KEY。':''));
    $('installSummary').hidden=false;
    status('请确认目录和文件清单。安装后会在本机保存本次变更的文件名和校验值，用于撤销。'+
      (undo?'继续安装会替换上次撤销记录。':''));
  });
  $('applyGame').onclick=()=>run(async()=>{
    if (!approval || !game || JSON.stringify(values())!==preparedSettings) throw Error('请先重新准备安装。');
    const untested=tested===JSON.stringify(probeData())?'':'\n当前参数尚未通过试译。';
    if (!confirm('确认游戏已退出，向「'+game.name+'」安装并启用 Sakura 翻译？\n目标目录 · '+installPath+'\n'+
        $('installSummary').textContent+untested+(game.missing_bootstrap.length?'\n请确认已有加载器可以正常启动。':''))) return;
    status('正在备份、写入并校验…');
    const ticket=approval;
    invalidate();
    const done=await call('apply',{ticket});
    projectsUI.set(done.project);
    policyFor(done.project);
    if (done.project_error) projectsUI.status(done.project_error,true);
    undo=done.undo;
    $('undoGame').hidden=false;
    $('gameOutputs').hidden=false;
    info('undoGame','撤销 '+game.name+' 的本次安装');
    game=null;
    info('planTitle','插件与配置已就绪');
    info('planText','已校验 '+done.files+' 个文件。可自行启动游戏检查未缓存对白。');
    $('packages').replaceChildren();
    status(done.backup?'备份位置 · '+done.backup:'已完成。只新增文件，未覆盖旧文件。',true);
    info('planHint',done.saved?'重新选择同一目录可撤销上次安装。若文件后来被改动，助手会停止还原。':
      '无法写入本机安装记录，只有本次会话可以直接撤销。请留意备份位置。');
    info('gameStatus','已写入插件和配置。助手不会自动启动游戏。');
  });
  $('undoGame').onclick=()=>run(async()=>{
    if (!undo || !confirm($('undoGame').textContent+'？请确认已退出游戏。会还原上次更新并移除上次新增的文件。文件如有改动则停止。')) return;
    await journal.flush();
    await call('undo',{ticket:undo});
    GameReview.clear();projectsUI.set(null);policyFor(null);
    undo=null; game=null; invalidate();
    $('undoGame').hidden=$('gameInfo').hidden=true;
    $('packages').replaceChildren();
    info('gameStatus','请选择游戏目录。');info('planTitle','安装预览');info('planText','请重新识别后再安装。');
    status('已撤销安装，原始备份保留。',true);
  });
  go('game');
  run(async()=>{
    await initModelDefaults(call,p=>{
      if (changed || fileName || game) return;
      $('ApiModel').value=p.model;
      $('ApiProtocol').value=p.protocol==='responses'?'Responses':'ChatCompletions';
      $('Endpoint').value=p.endpoint;
      $('profile').value=[...$('profile').options].find(o=>o.value.toLowerCase()===p.profile).value;
      $('TemperatureOverride').value=p.temperature ?? '';
      $('TopPOverride').value=p.top_p ?? '';
      $('UseApiKey').checked=false;
      $('reuseModel').checked=true;
      update();refresh();
    });
    await choose(true);
    if (!game && nav('game').getAttribute('aria-pressed')==='true') await projectsUI.open();
  });
})();
