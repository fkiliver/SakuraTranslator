'use strict';

const GameReview = (() => {
  const $ = id => document.getElementById(id);
  const hero = document.querySelector('.hero'), title = hero.querySelector('h1'), caption = hero.querySelector('p');
  const modes = {
    game:['接入 Unity 游戏','选择游戏目录，自动匹配运行环境和插件。','预览文件变化后确认安装，原有配置会先备份。'],
    connection:['模型接口','设置模型地址、提示词模板和采样参数。','可导入现有 INI 或与 RPGMaker 共用模型预设。'],
    config:['策略与词表','选择剧情上下文、保护控制符和锁定译名。','导出配置时保留其他插件设置。'],
    proof:['译文校对','检查游戏缓存中的原文和译文。','只导出改动过的条目，保留原有翻译文件。'],
    logs:['日志诊断','从启动和翻译记录中定位问题。','在本机整理检查建议，分享摘要时无需附上原文。']
  };
  let active = 'config';
  function switchMode(name) {
    active = name;
    for (const button of document.querySelectorAll('[data-mode]')) {
      const mode = button.dataset.mode;
      button.setAttribute('aria-pressed', mode === name);
      $(mode).hidden = mode !== name;
      if ($(mode+'Tools')) $(mode+'Tools').hidden = mode !== name;
    }
    $('configTools').hidden = !['config','connection'].includes(name);
    title.textContent = modes[name][0];
    caption.replaceChildren(modes[name][1],document.createElement('br'),modes[name][2]);
    if (name === 'config' || name === 'connection') update();
    else {
      notice('');
      if (name === 'proof') refreshDictionary();
    }
  }
  document.querySelectorAll('[data-mode]').forEach(btn => btn.onclick = () => switchMode(btn.dataset.mode));
  switchMode('connection');
  $('backToConfig').onclick = () => switchMode('config');

  function bindFile(inputId, openIds, mode, load) {
    const input = $(inputId);
    for (const button of openIds) $(button).onclick = () => input.click();
    let revision = 0;
    input.onchange = async () => {
      const file = input.files[0];
      input.value = '';
      if (!file) return;
      const current = ++revision;
      try {
        const text = Ini.decode(await file.arrayBuffer());
        if (current === revision && mode === active) load(text,false);
      } catch (e) {
        if (current === revision && mode === active)
          notice(e instanceof TypeError ? '无法解码文件。请使用 UTF-8 或带 BOM 的 UTF-16。' : e.message);
      }
    };
  }

  let rows = [], page = 0, skipped = 0, demo = false, unsaved = false;
  let project=null, tracked=false, checkedCount=0, conflicts=0, orphans=0;
  function commitRows(list,exported=false) {
    if (tracked) project.mark(list,false,exported);
  }
  function reviewed(row,value) {
    const ok=!!value && !row.audit.errors.length;
    if (!!row.checked!==ok) checkedCount+=ok?1:-1;
    if (row.previous!==undefined) conflicts--;
    delete row.previous;
    row.checked=ok;
  }
  function attachProject(binding) {
    tracked=!!binding && !!project;
    checkedCount=conflicts=orphans=0;
    $('pendingRows').hidden=$('reviewedRows').hidden=$('conflictRows').hidden=!tracked;
    if (!project) return;
    project.bind(binding);
    $('pcCommit').hidden=!tracked;
    if (!tracked) return;
    const current=new Map(rows.map(row=>[row.source,row])),rebased=[];
    for (const [source,base,value,checked] of binding.edits) {
      const row=current.get(source);
      if (!row) { orphans++;continue; }
      if (row.original!==base && row.original!==value) {
        row.previous=value;conflicts++;
        continue;
      }
      row.text=value;
      check(row);
      reviewed(row,checked);
      if (row.original!==base) rebased.push(row);
    }
    const p=binding.project;
    if (!binding.rev || rebased.length || p.total!==rows.length || p.done!==checkedCount ||
        p.modified!==changed || p.alerts!==alertCount()) commitRows(rebased);
    else $('pcSaved').textContent='已恢复校对进度 · 修改自动保存在本机';
  }
  function alertCount() {
    return alerts+(conflicts?rows.filter(r=>r.previous!==undefined && !r.audit.errors.length && !r.audit.hints.length).length:0);
  }
  function reviewOptions(row,reset) {
    const tools=document.createElement('div'),mark=document.createElement('button');
    tools.className='reviewActions';
    mark.type='button';mark.className='reviewCheck';
    const paint=()=>{
      mark.textContent=row.checked?'已校':'确认';
      mark.setAttribute('aria-pressed',!!row.checked);
      mark.title=row.audit.errors.length?'先修正格式问题':row.checked?'取消校对确认':'标为已校对';
      mark.disabled=!!row.audit.errors.length || row.previous!==undefined;
    };
    mark.onclick=()=>{
      reviewed(row,!row.checked);
      commitRows([row]);paint();stats();
      if (['checked','unchecked'].includes($('cacheFilter').value)) render();
    };
    tools.append(mark,reset);paint();
    return {tools,paint};
  }
  let changed = 0, alerts = 0, blocked = 0;
  const size = 25;
  let dictionary = '', lookup, termError = '', lineLimit=0;
  $('lineLimit').onchange=()=>{
    lineLimit=Number($('lineLimit').value);
    $('cacheFilter').querySelector('[value=width]').disabled=!lineLimit;
    if (!lineLimit && $('cacheFilter').value==='width') $('cacheFilter').value='all';
    $('widthNote').hidden=!lineLimit;
    for (const row of rows) check(row);
    commitRows([]);
    page=0;
    render();
  };
  function refreshDictionary() {
    let raw = '';
    termError = '';
    try {
      if ($('DictMode').value !== 'None') raw = glossaryJson();
    } catch (error) {
      termError = '未启用术语检查。' + error.message;
      notice(termError);
    }
    if (raw === dictionary) return;
    dictionary = raw;
    lookup = raw ? GameSyntax.dictionary(JSON.parse(raw)) : null;
    for (const row of rows) check(row);
    if (rows.length) { page = 0; render();commitRows([]); }
  }
  function loadCache(text,sample,gameName='',binding=null) {
    const parsed = Inspection.parseCache(text);
    if (project?.pending()) { notice('请先保存当前工程，再打开其他缓存。');return; }
    if (unsaved && !tracked && !confirm('还有未导出的校对内容。确定换文件吗？')) return;
    if (gameName) switchMode('proof');
    rows = parsed.rows;
    skipped = parsed.skipped;
    demo = sample;
    unsaved = false;
    page = changed = alerts = blocked = 0;
    for (const row of rows) check(row);
    attachProject(binding);
    $('cacheSearch').value = '';
    $('cacheFilter').value = 'all';
    $('proofIntro').hidden = true;
    $('proofTable').hidden = false;
    $('cacheTitle').textContent = sample ? '示例 · 魔法书店' : gameName ? gameName+' · 译文缓存' : '本地译文';
    notice(termError);
    render();
  }
  function check(row) {
    if (row.audit) count(row,-1);
    row.audit = Inspection.audit(row.source,row.text,lookup,lineLimit);
    row.modified = row.original !== row.text;
    count(row,1);
  }
  function count(row,delta) {
    if (row.audit.errors.length || row.audit.hints.length) alerts += delta;
    if (row.modified) {
      changed += delta;
      if (row.audit.errors.length) blocked += delta;
    }
  }
  function stats() {
    $('cacheSummary').textContent = [rows.length+' 条', alertCount()+' 条需复核', changed+' 条已修改',
      ...(tracked ? [checkedCount+' 条已校对'] : []),
      ...(conflicts ? [conflicts+' 条缓存已变化，请选择保留哪一版'] : []),
      ...(orphans ? [orphans+' 条工程记录未命中，仍保留在本机'] : []),
      ...(blocked ? [blocked+' 条修改仍有格式错误'] : []),
      ...(skipped ? ['跳过 '+skipped+' 行重复项、规则或无效记录'] : [])].join('  ·  ');
    $('cacheSave').disabled = !changed || !!blocked;
    $('cacheSave').title = blocked ? '请修正或还原已修改条目中的格式错误' : '仅导出手工修改的条目';
  }
  function showTags(node,row) {
    node.replaceChildren();
    for (const [label,kind] of [
      ...row.audit.errors.map(t => [t,'risk']),
      ...row.audit.hints.map(t => [t,'hintTag']),
      ...(row.modified ? [['已修改','ok']] : [])
    ]) {
      const tag = document.createElement('small');
      tag.className = kind;
      tag.textContent = label;
      node.append(tag);
    }
  }
  function render() {
    const search = $('cacheSearch').value.toLowerCase(), filter = $('cacheFilter').value;
    const selected = rows.filter(row => {
      const {errors,hints} = row.audit;
      if (filter === 'alert' && !errors.length && !hints.length && row.previous===undefined ||
          filter === 'edited' && !row.modified || filter==='checked' && !row.checked ||
          filter === 'unchecked' && row.checked || filter==='conflict' && row.previous===undefined ||
          filter === 'error' && !errors.length || filter === 'number' && !hints.includes('数字或百分比变化') ||
          filter === 'meaning' && !hints.includes('数值条件变化') ||
          filter === 'name' && !hints.some(h=>h.startsWith('专名或语言标签变化')) ||
          filter === 'quotes' && !hints.includes('对白引号变化') ||
          filter === 'address' && !hints.includes('句首称呼需核对') ||
          filter === 'width' && !hints.some(h=>h.startsWith('超出参考行宽'))) return false;
      return !search || row.source.toLowerCase().includes(search) || row.text.toLowerCase().includes(search);
    });
    page = Math.min(page,Math.max(0,Math.ceil(selected.length / size)-1));
    const start = page * size;
    const body = $('cacheRows');
    body.replaceChildren();
    for (const row of selected.slice(start,start+size)) {
      const line = document.createElement('div'), number = document.createElement('span');
      line.className = 'proofRow';
      number.textContent = row.line;
      const original = document.createElement('span'), cell = document.createElement('div');
      original.textContent = row.source;
      const input = document.createElement('textarea'), tags = document.createElement('div');
      input.rows = 1;
      input.value = row.text;
      input.setAttribute('aria-label','第 ' + row.line + ' 行译文');
      tags.className = 'checks';
      const reset = document.createElement('button');
      reset.textContent = '还原';
      reset.setAttribute('aria-label','还原第 ' + row.line + ' 行');
      reset.disabled = !row.modified;
      const actions=tracked?reviewOptions(row,reset):null;
      const change = text => {
        row.text = text;
        check(row);
        if (tracked) {
          reviewed(row,row.modified);
          actions.paint();commitRows([row]);
          cell.querySelector('.priorEdit')?.remove();
        }
        unsaved = changed > 0;
        reset.disabled = !row.modified;
        showTags(tags,row);
        stats();
        notice('');
      };
      input.oninput = () => change(Inspection.restoreLines(row.source,input.value));
      reset.onclick = () => { input.value = row.original; change(row.original); };
      showTags(tags,row);
      cell.append(input,tags);
      if (row.previous!==undefined) {
        const diff=document.createElement('div'),label=document.createElement('p');
        diff.className='priorEdit';
        label.textContent='底稿有变化。上次工程译文 · '+row.previous;
        const take=document.createElement('button'),keep=document.createElement('button');
        take.textContent='沿用工程';keep.textContent='保留新缓存';
        take.onclick=()=>{input.value=row.previous;change(row.previous);render();};
        keep.onclick=()=>{change(row.original);render();};
        diff.append(label,take,keep);cell.append(diff);
      }
      line.append(number,original,cell,actions?.tools||reset);
      body.append(line);
    }
    stats();
    $('cacheRange').textContent = !selected.length ? '没有匹配的条目' :
      (start+1)+' – '+Math.min(start+size,selected.length)+' / '+selected.length+' 条';
    $('cachePrev').disabled = !page;
    $('cacheNext').disabled = start+size >= selected.length;
  }
  $('cacheFilter').onchange = $('cacheSearch').oninput = () => { page = 0; render(); };
  $('cachePrev').onclick = () => { page--; render(); };
  $('cacheNext').onclick = () => { page++; render(); };
  bindFile('cacheInput',['cacheOpen','chooseCache'],'proof',loadCache);
  $('importPatch').onclick = () => $('patchInput').click();
  $('patchInput').onchange = async event => {
    const file = event.target.files[0], destination = rows;
    event.target.value = '';
    if (!file) return;
    try {
      const text = Ini.decode(await file.arrayBuffer());
      if (destination !== rows || active !== 'proof') return;
      const plan = Inspection.planPatch(rows,Inspection.parseCache(text),lookup);
      const counts = '可合并 ' + plan.changes.length + ' 条，已相同 ' + plan.same + ' 条，保留当前修改 ' +
        plan.edited + ' 条，未匹配 ' + plan.missing + ' 条，跳过规则、重复或异常 ' + plan.skipped + ' 行。';
      if (!plan.changes.length) { notice(counts); return; }
      if (!confirm(counts + '\n只合并相同原文的译文。导出文件不含未匹配的旧条目，请备份旧补丁。\n继续合并吗？')) return;
      for (const {row,text} of plan.changes) { row.text = text; check(row);reviewed(row,true); }
      commitRows(plan.changes.map(item=>item.row));
      unsaved = true;
      $('cacheFilter').value = 'edited';
      $('cacheSearch').value = '';
      page = 0;
      render();
      notice('已合并 ' + plan.changes.length + ' 条。可逐条还原。请保留旧补丁备份。');
    } catch (e) { notice('合并失败。' + e.message); }
  };
  $('fixNames').onclick=async()=>{
    const current=()=>JSON.parse(glossaryJson() || '{}');
    const source=rows;
    try {
      await TermReview.reviewNames(source,current,items=>{
        if (source!==rows || active!=='proof' || items.some(i=>i.row.text!==i.before))
          throw Error('当前文件发生变化，请重新检查。');
        if (items.some(i=>Inspection.audit(i.source,i.after,lookup,lineLimit).errors.length))
          throw Error('存在不安全的格式，请先逐条核对。');
        for (const item of items) { item.row.text=item.after;check(item.row);reviewed(item.row,true); }
        commitRows(items.map(item=>item.row));
        unsaved=true;
        $('cacheFilter').value='edited';$('cacheSearch').value='';
        page=0;render();
        notice('已统一 '+items.length+' 条说话人。可逐条还原，导出补丁后生效。');
      });
    } catch(e) { notice(e.message); }
  };
  $('discoverTerms').onclick = async () => {
    const current=()=>JSON.parse(glossaryJson() || '{}');
    const source=rows;
    try {
      await TermReview.open(source,current,additions=>{
        if (source!==rows || active!=='proof') throw Error('当前文件已变化，请重新提取。');
        const enable=!Object.keys(current()).length && $('DictMode').value==='None';
        for (const [key,value] of Object.entries(additions)) addTerm(key,...GameSyntax.validate(key,value));
        if (enable) $('DictMode').value='MatchOriginalText';
        update();
        refreshDictionary();
        const enabled=$('DictMode').value!=='None';
        notice('已加入 '+Object.keys(additions).length+' 个专名。'+
          (enabled?'请在翻译配置助手导出 INI 或词表。':'术语发送仍关闭，请在配置助手的术语表中选择发送方式。'));
      },'当前缓存');
    } catch (error) { notice('请先检查配置助手中的词表。'+error.message); }
  };
  $('cacheSample').onclick = () => loadCache([
    '「いらっしゃい、{{A}}さん！」=「欢迎，{{A}}！」',
    '魔法書を{0}冊買いますか？=购买魔法书吗？',
    '小さな鍵=小さな钥匙',
    '店主\\nまた来てね。=店主\\n下次再来。',
    '<color\\=#79afde>月の光</color>=<color\\=#79afde>月光</color>',
    'ミカ「この本は？」=美嘉「这本书呢？」',
    'ﾐｶ「また来るね！」=米卡「我还会再来！」',
    '星乃「一緒に行こう」=星乃「一起去吧」'
  ].join('\n'),true);
  $('cacheSave').onclick = () => {
    try {
      download(demo ? 'SakuraCorrections.example.txt' : 'SakuraCorrections.txt', Inspection.exportPatch(rows));
      commitRows([],true);
      unsaved = false;
      notice(demo ? '这是示例补丁，无需放进游戏目录。' :
        '已导出 '+changed+' 条修改。先备份已有补丁，再把新文件放在游戏翻译缓存旁边。');
    } catch (error) { notice(error.message); }
  };
  window.addEventListener('beforeunload',event => {
    if ((unsaved && !tracked) || project?.pending()) {event.preventDefault(); event.returnValue = true;}
  });

  let diagnostics;
  function finding(title,tip,extra='') {
    const card = document.createElement('article'), heading = document.createElement('div');
    heading.className = 'row';
    const label = document.createElement('h3'), info = document.createElement('small');
    label.textContent = title;
    info.textContent = extra;
    heading.append(label,info);
    const p = document.createElement('p');
    p.textContent = tip;
    card.append(heading,p);
    $('findings').append(card);
  }
  function loadLog(text,sample) {
    diagnostics = Inspection.diagnose(text);
    const {xunity,sakura,success,findings} = diagnostics;
    notice('');
    $('logIntro').hidden = true;
    $('logResult').hidden = false;
    $('logSave').disabled = false;
    const problems=findings.filter(item=>item.level!=='info').length;
    $('logTitle').textContent = (sample ? '示例日志' : '当前日志') + ' · ' + problems + ' 类已知问题' +
      (findings.length>problems?' · '+(findings.length-problems)+' 条提示':'');
    $('evidence').replaceChildren();
    for (const [name,value] of [['XUnity 相关记录',xunity ? '已发现' : '未发现'],
      ['Sakura 相关记录',sakura ? '已发现' : '未发现'],['成功请求的调试记录',success+' 条']]) {
      const card = document.createElement('div'), number = document.createElement('b');
      number.textContent = value;
      card.append(name,number);
      $('evidence').append(card);
    }
    $('findings').replaceChildren();
    for (const item of findings)
      finding(item.title,item.tip,item.count+' 次 · 最近在第 '+item.line+' 行');
    if (!problems) {
      if (!xunity && !sakura) finding('未发现相关记录','检查日志是否来自本次游戏启动，并核对加载器是否与游戏位数和运行环境匹配。');
      else if (!sakura) finding('先确认插件是否加载','查看 XUnity 面板里是否有 Sakura Translator。核对 DLL 目录和 [Service] 下的 Endpoint。');
      else if (success) finding('模型已有成功请求','若游戏仍未显示译文，请检查缓存、人工翻译文件和字体。可切换到译文校对查看缓存。');
      else finding('还需一次试译','打开翻译策略中的调试记录，重启游戏，触发一条新对白后重新检查日志。');
    }
  }
  bindFile('logInput',['logOpen','chooseLog'],'logs',loadLog);
  $('logSample').onclick = () => loadLog([
    '[Info : XUnity.AutoTranslator] Loaded Sakura Translator',
    'Sakura: HTTP 401. Check Endpoint, ApiModel and UseApiKey.',
    'Sakura: Request timed out. Check the model server or RequestTimeoutSeconds.',
    'Sakura: HTTP 401. Check Endpoint, ApiModel and UseApiKey.',
    'Sakura: GalTranslV3, 14 -> 11 chars, 210 ms, retries=0',
    'Sakura: Game text mismatch. Check placeholders, rich text tags and line breaks.'
  ].join('\n'),true);
  $('logSave').onclick = () => {
    download('Sakura-diagnostics.txt',Inspection.summary(diagnostics));
    notice('已导出问题类别、次数、行号和排查建议，不含原始日志。');
  };
  return {
    canSwitch:()=>tracked || !unsaved || confirm('有尚未导出的校对修改。切换游戏会清空当前校对和日志，继续吗？'),
    track(journal) { project=journal; },
    changes(dirty) {
      return {edits:Array.from(dirty,r=>[r.source,r.original,r.text,!!r.checked]),
        done:checkedCount,total:rows.length,modified:changed,alerts:alertCount()};
    },
    clear() {
      attachProject(null);
      rows=[];unsaved=false;diagnostics=null;
      changed=alerts=blocked=page=skipped=0;
      $('proofIntro').hidden=$('logIntro').hidden=false;
      $('proofTable').hidden=$('logResult').hidden=true;
      $('cacheSave').disabled=$('logSave').disabled=true;
      for (const id of ['cacheRows','findings','evidence']) $(id).replaceChildren();
    },
    open(kind,doc) {
      if (kind==='cache') {
        loadCache(doc.text,false,doc.game,doc.binding);
      } else {
        switchMode('logs');
        loadLog(doc.text,false);
        $('logTitle').textContent=doc.game+' · '+$('logTitle').textContent;
      }
    }
  };
})();
