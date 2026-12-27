'use strict';

// Both tools consume the same literal game syntax and glossary format. Discover
// candidates from visible prose only. Nothing here contacts a translation service.
const TermReview = (() => {
  const syntax=typeof module==='undefined' ? GameSyntax : require('./game-text.js');
  const menu=new Set(('セーブ ロード オートセーブ タイトル ニューゲーム コンティニュー メニュー オプション '+
    'キャンセル アイテム スキル ステータス パーティ パーティー ボタン ゲーム システム ゲームオーバー '+
    'バックログ オート スキップ ヘルプ チュートリアル イベント ボイス テキスト テスト リセット レベル').split(' '));
  const kana=/[ァ-ヺーｦ-ﾟ\u3099\u309a]+(?:[・･][ァ-ヺーｦ-ﾟ\u3099\u309a]+)*/gu;
  const label=/^(?:【([^】\r\n]{1,24})】|([^「『“：:\r\n]{1,24})(?=[「『“：:]))/u;
  const valid=/^[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}A-Za-zＡ-Ｚａ-ｚー々・･\u3099\u309a\uff9e\uff9f]+$/u;
  const key=s=>s.replace(/[\uff01-\uff5e]|[\uff66-\uff9d][\uff9e\uff9f]?/g,v=>v.normalize('NFKC')).normalize('NFC');
  const simple=s=>s.length<=24 && valid.test(s) && /[\p{L}]/u.test(s);
  function speaker(line) {
    const m=label.exec(line);
    if (!m) return '';
    const name=(m[1]||m[2]).trim();
    if (!simple(name) || (!m[1] && /[はがのをへとにで]$/.test(name))) return '';
    return name;
  }
  function aligned(left,right) {
    return !right.broken && left.controls.length===right.controls.length &&
      left.controls.every((c,i)=>c===right.controls[i]) && !syntax.numbersChanged(left,right) &&
      !syntax.meaningChanged(left,right) && !syntax.nameChanged(left,right);
  }
  function collector(dict) {
    const known=new Set(Object.keys(dict).map(key)), index=new Map();
    let seen=0;
    function add(source,text,number) {
      seen++;
      if (!syntax.japanese.test(source) || !/[ァ-ヺｦ-ﾟ「『“【：:（(]/.test(source)) return;
      const left=syntax.scan(source);
      if (left.broken) return;
      const lines=left.plain.split(/\r\n?|\n/);
      let translated;
      function parallel(i) {
        if (!translated) {
          const right=text && !/<\/?think>|\0/i.test(text) && syntax.scan(text,left);
          translated=right && aligned(left,right) ? right.plain.split(/\r\n?|\n/) : [];
        }
        return (translated[i]||'').trim();
      }
      for (const [i,raw] of lines.entries()) {
        const line=raw.trim(), name=speaker(line), annotated=syntax.nameLabel(line);
        function record(word,isSpeaker,pos,alias) {
          const term=key(word);
          if (menu.has(term) || !syntax.japanese.test(term) || !simple(term) ||
              (!isSpeaker && (term.length<2 || /^[ァィゥェォッャュョヮンー]+$/u.test(term)))) return;
          let item=index.get(term);
          if (!item) {
            item={source:term,count:0,speaker:false,choices:new Map()};
            index.set(term,item);
          }
          if (item.last!==seen) { item.count++; item.last=seen; }
          if (!item.example || (isSpeaker && !item.speaker)) {
            const start=Math.max(0,pos-14), end=pos+word.length+24;
            item.example=(start?'…':'')+line.slice(start,end)+(end<line.length?'…':'');
            item.row=number??seen;
          }
          if (isSpeaker) item.speaker=true;
          // An annotated name is safe to align only when the exact same alias is present.
          if (alias) item.annotated=true;
          if (!isSpeaker && !alias && line!==word) return;
          const pair=alias && syntax.nameLabel(parallel(i));
          const target=alias ? (pair?.alias===alias ? pair.name : '') :
            isSpeaker ? speaker(parallel(i)) : parallel(i);
          if (!simple(target) || /[ぁ-ゖァ-ヺｦ-ﾟ]/.test(target) || key(target)===term) return;
          item.choices.set(target,(item.choices.get(target)||0)+1);
        }
        if (annotated && simple(annotated.name)) {
          record(annotated.name,false,0,annotated.alias);
          continue;
        }
        if (name) record(name,true,0);
        const start=name ? line.indexOf(name)+name.length : 0;
        for (const m of line.slice(start).matchAll(kana)) record(m[0],false,start+m.index);
      }
    }
    function finish() {
      const items=[];
      let existing=0;
      for (const item of index.values()) {
        if (!item.speaker && !item.annotated && item.count<2) continue;
        if (known.has(item.source)) { existing++; continue; }
        const choices=[...item.choices].sort((a,b)=>b[1]-a[1]);
        const {source,count,speaker,example,row}=item;
        items.push({source,count,speaker,example,row,choices,...(item.annotated?{annotated:true}:{}),target:choices.length===1?choices[0][0]:''});
      }
      items.sort((a,b)=>Number(b.choices.length>1)-Number(a.choices.length>1) ||
        Number(b.speaker)-Number(a.speaker) || b.count-a.count || a.row-b.row);
      return {items,existing};
    }
    return {add,finish};
  }
  function merge(dict,chosen) {
    const additions=Object.create(null), known=new Set(Object.keys(dict).map(key));
    for (const {source,target,lock} of chosen) {
      if (known.has(key(source))) throw Error('词表中已有「'+source+'」或其宽度变体，请先核对。');
      const name=target.trim();
      if (!name || syntax.scan(name).controls.length) throw Error('请为「'+source+'」填写不含控制符的译名。');
      const value=lock?[name,'','lock']:name;
      syntax.validate(source,value);
      additions[source]=value;
      known.add(key(source));
    }
    return additions;
  }

  // Compare the whole entry. A changed note or lock is a conflict, even when
  // the translated name did not change. Never pick a spelling from a tie.
  function planMerge(current,incoming) {
    function group(dict) {
      const forms=new Map();
      for (const [source,value] of Object.entries(dict)) {
        const norm=key(source);
        const [target,note='',lock='']=syntax.validate(source,value);
        if (!forms.has(norm)) forms.set(norm,[]);
        forms.get(norm).push({source,target,note,lock,value});
      }
      return forms;
    }
    const existing=group(current), items=[];
    let same=0, conflicts=0, additions=0;
    const ambiguous=[];
    for (const [term,entries] of group(incoming)) {
      const previous=existing.get(term)||[];
      if (previous.length>1 || entries.length>1) {
        ambiguous.push([...new Set([...previous,...entries].map(e=>e.source))].join(' / '));
        continue;
      }
      const [before]=previous, [after]=entries;
      if (before && ['target','note','lock'].every(k=>before[k]===after[k])) { same++; continue; }
      if (before) conflicts++; else additions++;
      items.push({source:before?.source??after.source,before,after});
    }
    items.sort((a,b)=>Number(!!b.before)-Number(!!a.before));
    return {items,same,conflicts,additions,ambiguous};
  }
  function combine(current,selected) {
    const out=Object.assign(Object.create(null),current);
    for (const {source,after} of selected) {
      syntax.validate(source,after.value);
      out[source]=after.value;
    }
    return out;
  }

  // All game text is written via textContent or input.value.
  function make(type,cls,text) {
    const el=document.createElement(type);
    if (cls) el.className=cls;
    if (text!==undefined) el.textContent=text;
    if (type==='button') el.type='button';
    return el;
  }
  function frame(title) {
    const dialog=make('dialog','termReview'), head=make('div','trHead'), foot=make('div','trFoot');
    const heading=make('h2','',title), close=make('button','trClose','✕');
    const note=make('p','trNote','正在扫描本地文本…'), alert=make('p','trAlert');
    heading.id='termReviewTitle';
    dialog.setAttribute('aria-labelledby',heading.id);
    close.setAttribute('aria-label',title==='提取专名'?'关闭专名候选':title==='统一说话人'?'关闭说话人修正':'关闭合并预览');
    close.onclick=()=>dialog.close();
    alert.setAttribute('role','alert');
    head.append(heading,close);
    dialog.append(head,note);
    dialog.onclose=()=>dialog.remove();
    document.body.append(dialog);
    dialog.showModal();
    return {dialog,foot,note,alert};
  }

  async function open(rows,readDict,apply,origin) {
    const scanner=collector(readDict());
    const {dialog,foot,note,alert}=frame('提取专名');
    let last=performance.now(), parsed=0;
    try {
      for (const {source,text,line} of rows) {
        scanner.add(source,text,line);
        if (++parsed%128===0 && performance.now()-last>24) {
          note.textContent='已扫描 '+parsed+' 条 · 仅在本地处理';
          await new Promise(resolve=>setTimeout(resolve,0));
          if (!dialog.open) return;
          last=performance.now();
        }
      }
    } catch (error) { dialog.close(); throw error; }
    const {items,existing}=scanner.finish();
    note.textContent=origin+' · '+parsed+' 条原文，找到 '+items.length+' 个候选，已跳过 '+existing+' 个已有词条。';
    const guide=make('p','trGuide','读取说话人、重复片假名和带英文别名的独立词条。改译名会自动勾选，默认仅作提示。确认前请核对同名角色和语境。');
    const bar=make('div','trBar'), search=make('input'), filter=make('select');
    search.type='search';
    search.placeholder='搜索原名或译名';
    search.setAttribute('aria-label',search.placeholder);
    filter.setAttribute('aria-label','候选类型');
    const categories=[
      ['全部候选',()=>true],['说话人',i=>i.speaker],
      ['英文别名',i=>i.annotated],['高频片假名',i=>!i.speaker && !i.annotated],['译名冲突',i=>i.choices.length>1]
    ];
    for (const [title,accept] of categories) filter.add(new Option(title+' · '+items.filter(accept).length));
    bar.append(search,filter);
    const list=make('div','trList'), nav=make('div','trNav'), pageLabel=make('span');
    const prev=make('button','','←'), next=make('button','','→'), save=make('button','primary');
    prev.setAttribute('aria-label','上一页专名');
    next.setAttribute('aria-label','下一页专名');
    nav.append(prev,pageLabel,next);
    foot.append(nav,save);
    dialog.append(guide,bar,list,alert,foot);
    const selected=new Set(), size=5;
    let page=0;
    function count() {
      save.disabled=!selected.size;
      save.textContent='加入词表 · '+selected.size;
      alert.textContent='';
    }
    function render() {
      const query=key(search.value.trim()).toLowerCase();
      const matches=items.filter(item=>categories[filter.selectedIndex][1](item) &&
        (!query || [item.source,item.target,...item.choices.map(c=>c[0])].some(s=>key(s).toLowerCase().includes(query))));
      const start=page*size;
      list.replaceChildren();
      if (!matches.length) list.append(make('p','trEmpty',items.length?'没有匹配的专名，请调整筛选。':'暂无新候选。试试带说话人标记的对白，或在不同条目里重复出现的片假名。'));
      for (const item of matches.slice(start,start+size)) {
        const row=make('div','trItem'), tick=make('input'), details=make('div','trDetails');
        tick.type='checkbox';
        tick.checked=selected.has(item);
        tick.setAttribute('aria-label','选用 '+item.source);
        const title=make('b','',item.source), meta=make('small','',(item.speaker?'说话人':item.annotated?'英文别名':'片假名')+' · '+item.count+' 条 · 第 '+item.row+' 条');
        details.append(title,meta,make('div','trExample',item.example));
        const edit=make('input','trTarget'), label=make('label','trLock'), pin=make('input');
        edit.value=item.target;
        edit.placeholder=item.choices.length>1?'请选择或填写译名':'填写译名';
        edit.setAttribute('aria-label',item.source+' 的译名');
        edit.autocomplete='off';
        pin.type='checkbox';
        pin.checked=!!item.lock;
        pin.setAttribute('aria-label','锁定 '+item.source);
        label.append(pin,'锁定');
        row.append(tick,details,edit,label);
        tick.onchange=()=>{
          if (tick.checked) selected.add(item); else selected.delete(item);
          count();
        };
        edit.oninput=()=>{
          item.target=edit.value;
          tick.checked=!!item.target.trim();
          tick.onchange();
        };
        pin.onchange=()=>{ item.lock=pin.checked; if (item.target.trim()) edit.oninput(); };
        if (item.choices.length>1) {
          const choices=make('div','trChoices');
          choices.append(make('small','','译名冲突'));
          for (const [value,hits] of item.choices.slice(0,6)) {
            const option=make('button','',value+' × '+hits);
            option.onclick=()=>{ edit.value=value; edit.oninput(); edit.focus(); };
            choices.append(option);
          }
          if (item.choices.length>6) choices.append(make('small','','另有 '+(item.choices.length-6)+' 种'));
          row.append(choices);
        }
        list.append(row);
      }
      list.scrollTop=0;
      prev.disabled=!page;
      next.disabled=start+size>=matches.length;
      pageLabel.textContent=matches.length?(start+1)+'–'+Math.min(start+size,matches.length)+' / '+matches.length:'0 条';
      count();
    }
    prev.onclick=()=>{ page--; render(); };
    next.onclick=()=>{ page++; render(); };
    search.oninput=filter.onchange=()=>{ page=0; render(); };
    save.onclick=()=>{
      try {
        const additions=merge(readDict(),selected);
        apply(additions);
        dialog.close();
      } catch (error) { alert.textContent=error.message; }
    };
    render();
    if (items.length) search.focus();
  }
  function openMerge(readDict,incoming,apply) {
    const current=readDict();
    const {items,same,conflicts,additions,ambiguous}=planMerge(current,incoming);
    const {dialog,foot,note,alert}=frame('合并词表');
    const guide=make('p','trGuide','默认只选新增，筛选和翻页保留勾选。选中冲突项会替换译名、备注和锁定状态，保留原名写法。');
    note.textContent='新增 '+additions+' 条 · 冲突 '+conflicts+' 条 · 相同 '+same+' 条';
    if (ambiguous.length) {
      const detail=make('details','trGuide');
      detail.append(make('summary','','跳过 '+ambiguous.length+' 组重复的全半角或组合写法，点此查看'),
                    make('p','',ambiguous.join('、')));
      dialog.append(detail);
    }
    const bar=make('div','trBar'), search=make('input'), filter=make('select');
    search.type='search';
    search.placeholder='搜索原名、译名或备注';
    search.setAttribute('aria-label',search.placeholder);
    filter.setAttribute('aria-label','筛选合并项');
    for (const [value,label] of [['all','全部变更'],['conflict','仅冲突'],['new','仅新增']]) {
      const option=make('option','',label);
      option.value=value;
      filter.append(option);
    }
    const reset=make('button','','只选新增'), clear=make('button','','清空选择');
    bar.append(search,filter,reset,clear);
    const list=make('div','trList'), nav=make('div','trNav'), pages=make('span');
    const prev=make('button','','←'), next=make('button','','→'), save=make('button','primary');
    prev.setAttribute('aria-label','上一页变更');
    next.setAttribute('aria-label','下一页变更');
    nav.append(prev,pages,next);
    foot.append(nav,save);
    dialog.append(guide,bar,list,alert,foot);
    let selected, page=0;
    const size=6;
    function count() {
      const changes=[...selected].filter(item=>item.before).length;
      save.textContent='合并 '+selected.size+' 条'+(changes?' · 替换 '+changes+' 条':'');
      save.disabled=!selected.size;
      clear.disabled=!selected.size;
    }
    function describe(term) {
      return term.target+' · '+(term.lock?'锁定':'普通')+(term.note?' · '+term.note:'');
    }
    function render() {
      const q=key(search.value.trim()).toLowerCase();
      const matches=items.filter(({before,after})=>
        (filter.value==='all' || (filter.value==='conflict')===!!before) &&
        (!q || [before,after].some(e=>e && key(e.source+' '+describe(e)).toLowerCase().includes(q))));
      list.replaceChildren();
      for (const item of matches.slice(page*size,(page+1)*size)) {
        const {source,before,after}=item;
        const row=make('label','trItem trMerge'), tick=make('input'), detail=make('div','trDetails');
        tick.type='checkbox';
        tick.checked=selected.has(item);
        tick.setAttribute('aria-label',(before?'替换 ':'新增 ')+source);
        tick.onchange=()=>{
          if (tick.checked) selected.add(item); else selected.delete(item);
          count();
        };
        detail.append(make('b','',source),make('small','',before?'冲突':'新增'));
        if (before) detail.append(make('div','trExample','当前　'+describe(before)));
        detail.append(make('div','trIncoming','导入　'+describe(after)+(source===after.source?'':'　原名 '+after.source)));
        row.append(tick,detail);
        list.append(row);
      }
      if (!matches.length) list.append(make('p','trEmpty',items.length?'未找到符合条件的变更。':'没有需要合并的词条。现有词表保持不变。'));
      list.scrollTop=0;
      prev.disabled=page===0;
      next.disabled=(page+1)*size>=matches.length;
      pages.textContent=matches.length?(page*size+1)+'–'+Math.min((page+1)*size,matches.length)+' / '+matches.length:'0 条';
      count();
    }
    prev.onclick=()=>{ page--; render(); };
    next.onclick=()=>{ page++; render(); };
    search.oninput=filter.onchange=()=>{ page=0; render(); };
    reset.onclick=()=>{ selected=new Set(items.filter(i=>!i.before)); render(); };
    clear.onclick=()=>{ selected.clear(); render(); };
    save.onclick=()=>{
      try {
        if (JSON.stringify(readDict())!==JSON.stringify(current)) throw Error('当前词表已改变，请重新打开合并预览。');
        apply(combine(current,selected),selected.size);
        dialog.close();
      } catch (error) { alert.textContent=error.message; }
    };
    reset.onclick();
    if (items.length) search.focus();
  }
  // Only a complete, visible speaker label can be replaced. Treat the syntax scanner's
  // parts as immutable boundaries. Never search/replace inside dialogue or markup.
  function nameFixer(dict) {
    const locks=new Map(), known=new Set();
    for (const [from,value] of Object.entries(dict)) {
      const id=key(from), [to,,pin]=syntax.validate(from,value);
      if (known.has(id)) locks.delete(id);
      else if (pin==='lock' && simple(to)) locks.set(id,to);
      known.add(id);
    }
    return function fix(source,text) {
      if (!text || source===text || !locks.size || /<\/?think>|\0/i.test(text) ||
          !/[「『“【：:]/.test(source)) return null;
      const left=syntax.scan(source), right=syntax.scan(text,left);
      if (left.broken || !aligned(left,right)) return null;
      const a=left.plain.split(/\r\n?|\n/), b=right.plain.split(/\r\n?|\n/);
      if (a.length!==b.length) return null;
      const names=[], edits=[];
      let part=0, cursor=0, offset=0;
      // Keep the original line separators and project only into visible segments.
      const endings=right.plain.match(/\r\n?|\n/g)||[];
      for (let i=0;i<a.length;i++) {
        const src=speaker(a[i].trim()), dst=speaker(b[i].trim());
        const target=locks.get(key(src));
        if (target && dst && dst!==target) {
          const at=offset+b[i].indexOf(dst);
          while (part<right.parts.length && cursor+right.parts[part].length<=at) {
            const c=right.controls[part] || '';
            cursor+=right.parts[part].length+(/^[\r\n]/.test(c)?c.length:1+(c.match(/[\r\n]/g)||[]).length);
            part++;
          }
          if (part>=right.parts.length || right.parts[part].slice(at-cursor,at-cursor+dst.length)!==dst)
            return null;
          names.push(src+' · '+dst+' → '+target);
          edits.push({part,start:at-cursor,end:at-cursor+dst.length,target});
        }
        offset+=b[i].length+(endings[i]||'').length;
      }
      if (!edits.length) return null;
      const parts=right.parts.slice();
      for (const {part,start,end,target} of edits.reverse())
        parts[part]=parts[part].slice(0,start)+target+parts[part].slice(end);
      const after=parts.map((p,i)=>p+(right.controls[i]||'')).join('');
      if (after===source || !aligned(left,syntax.scan(after,left))) return null;
      return {source,before:text,after,names};
    };
  }

  async function reviewNames(rows,readDict,apply) {
    const dict=readDict(), fix=nameFixer(dict);
    const {dialog,foot,note,alert}=frame('统一说话人');
    const candidates=[];
    let line=0, last=performance.now();
    try {
      for (const row of rows) {
        const result=fix(row.source,row.text);
        line++;
        if (result) candidates.push({...result,row,line:row.line??line});
        if (line%128===0 && performance.now()-last>24) {
          note.textContent='已检查 '+line+' 条';
          await new Promise(resolve=>setTimeout(resolve,0));
          if (!dialog.open) return;
          last=performance.now();
        }
      }
    } catch(e) { dialog.close();throw e; }
    note.textContent='检查 '+line+' 条 · '+candidates.length+' 条说话人与锁定译名不一致';
    const guide=make('p','trGuide','仅修正可见的姓名框、引号或冒号前的完整说话人。正文、脚本和控制符保持原样。请逐项核对同名角色与称呼。');
    const bar=make('div','trBar'),search=make('input'),all=make('button','','全选匹配'),none=make('button','','取消匹配');
    search.type='search';search.placeholder='按角色或正文筛选';
    search.setAttribute('aria-label','筛选说话人修正');
    bar.append(search,all,none);
    const list=make('div','trList'),nav=make('div','trNav'),pages=make('span');
    const prev=make('button','','←'),next=make('button','','→'),save=make('button','primary');
    prev.setAttribute('aria-label','上一页修正');next.setAttribute('aria-label','下一页修正');
    nav.append(prev,pages,next);foot.append(nav,save);
    dialog.append(guide,bar,list,alert,foot);
    const selected=new Set(),size=24;
    let page=0,matches=candidates;
    function count() {
      save.disabled=!selected.size;
      save.textContent='应用 '+selected.size+' 条修正';
    }
    function render() {
      list.replaceChildren();
      const start=page*size;
      if (!matches.length)
        list.append(make('p','trEmpty',candidates.length?'没有匹配的条目。':'没有可修正的说话人。请先在词表中锁定角色全名，或检查是否已有译文。'));
      for (const item of matches.slice(start,start+size)) {
        const label=make('label','trItem trMerge'), tick=make('input'), detail=make('div','trDetails');
        tick.type='checkbox';tick.checked=selected.has(item);
        tick.onchange=()=>{if (tick.checked) selected.add(item);else selected.delete(item);count();};
        detail.append(make('b','',item.names.join('　')),make('small','','第 '+item.line+' 条'),
          make('div','trExample','原译　'+item.before),make('div','trIncoming','修正　'+item.after));
        label.append(tick,detail);list.append(label);
      }
      list.scrollTop=0;
      pages.textContent=matches.length?(start+1)+'–'+Math.min(start+size,matches.length)+' / '+matches.length:'0';
      prev.disabled=!page; next.disabled=start+size>=matches.length;
      all.disabled=none.disabled=!matches.length;
      count();
    }
    prev.onclick=()=>{page--;render();};
    next.onclick=()=>{page++;render();};
    all.onclick=()=>{for (const item of matches) selected.add(item);render();};
    none.onclick=()=>{for (const item of matches) selected.delete(item);render();};
    search.oninput=()=>{
      const needle=key(search.value.trim()).toLowerCase();
      matches=candidates.filter(i=>key(i.names.join(' ')+i.source+i.before+i.after).toLowerCase().includes(needle));
      page=0;render();
    };
    save.onclick=()=>{
      try {
        if (JSON.stringify(readDict())!==JSON.stringify(dict)) throw Error('词表已更改，请重新检查。');
        apply([...selected]);dialog.close();
      } catch(e) { alert.textContent=e.message; }
    };
    render();
    if (candidates.length) search.focus();
  }

  return {collector,merge,open,planMerge,combine,openMerge,nameFixer,reviewNames};
})();
if (typeof module!=='undefined') module.exports=TermReview;
