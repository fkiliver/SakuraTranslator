'use strict';

// Parse literal game syntax without executing expressions. The Python / C# tests share game-syntax.json.
const GameSyntax = (() => {
  const japanese = /[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff\uff66-\uff9f]/;
  const resource = /(?:^|[/\\])(?:audio|img|movies|fonts|pictures|bgm|bgs|se|me)[/\\]|\.(?:(?![0-9]{3}$)[a-z0-9]{3}|jpeg|webp|webm|rpgmvp|rpgmvo|rpgmvm|ogg_|png_|m4a_|json|asset|prefab|unity|bundle)$/i;
  const pairs = {'(':')','[':']','{':'}','<':'>'};
  const quotes = "'\"`";
  const atom = /控制符【\d+】|⟦[SM]\d+⟧|\{\{[\w.:-]+\}\}|ZM[A-Z]Z|\{\{|\}\}|\{\w+(?:[ ]*,[ ]*-?\d+)?[ ]*(?::[^{}\r\n]+)?\}|%%|%(?:\d+\$)?[-+0]?\d*(?:\.\d+)?[sSdDifFuxX]|%\d+/y;
  const escape = /[\\\x1b¥￥](?:[A-Za-z_][A-Za-z_0-9]*|[{}\\$.|<>^!`])/y;
  const call = /\$?[A-Za-z_]\w*(?:\??\.[A-Za-z_$][\w$]*)*(?=(?:\?\.)?[\[(]|`)/y;
  // Require quotes or a numeric call followed by a member. A label such as
  // 装備(武器) and prose after player().次の森へ must remain visible.
  const local = String.raw`\u3041-\u3096\u30a1-\u30fa\u30fc\u3400-\u4dbf\u4e00-\u9fff\uff66-\uff9f`;
  const localStart = new RegExp(`[${local}]`);
  const localId = `[${local}][${local}0-9_]{0,31}`;
  const localCall = new RegExp(
    String.raw`(?:[A-Za-z_$][A-Za-z0-9_$]*\??\.)*${localId}` +
    String.raw`(?:\??\.[${local}A-Za-z_$][${local}A-Za-z0-9_$]{0,31})*` +
    String.raw`(?=(?:\?\.)?(?:[\[(][ \t]*['"\x60]|\([ \t]*[0-9]+[ \t]*\)\??\.[${local}A-Za-z_$]))`,'y');
  const member = new RegExp(String.raw`\??\.(?:[A-Za-z_$][A-Za-z0-9_$]*|${localId}(?=\??\.|[\[(]))`,'y');
  const indexKey = /[ \t]*['"\x60]/y;
  const tag = /<\/?(?:b|i|s|u|br|color|size|font|style|link|sprite|mark|pos|alpha|align|material|voffset|space|nobr|noparse|sub|sup|quad|indent|cspace|mspace|line-height|rotate|width|margin|gradient|ruby|rt|a|allcaps|uppercase|lowercase|smallcaps|strikethrough|font-weight|line-indent|margin-left|margin-right|page)(?=[\s=>/])|<#[0-9a-f]{3,8}>/iy;
  const symbol = /[♡♥❤⭐💕💗💖💘💝💞💓♪♫♬★☆✦✧◆◇※♂♀↑↓→←↔◎●○■□▶▼▲△▽][\ufe0e\ufe0f]?/uy;
  const code = /^\s*(?:[$a-z_][\w.$?]*\s*\(|(?:let|const|var|return|function)\b|\([^()]*\)\s*=>|[\w$]+\s*=>)/i;
  const match = (re,s,i) => { re.lastIndex=i; return re.test(s) ? re.lastIndex : 0; };

  function balanced(s,start) {
    const stack = [pairs[s[start]] || s[start]];
    for (let i=start+1;i<s.length;) {
      const c=s[i++], top=stack[stack.length-1];
      if (c==='\\' && (quotes.includes(top) || (quotes+'\\{}[]()<>').includes(s[i]))) i++;
      else if (c===top) {
        stack.pop();
        if (!stack.length) return i;
      } else if (quotes.includes(top)) {
        if (top==='`' && c==='$' && s[i]==='{') { stack.push('}'); i++; }
      } else if (quotes.includes(c)) stack.push(c);
      else if ('([{'.includes(c)) stack.push(pairs[c]);
      else if (')]}'.includes(c) && top!=='>') return -1;
      else if (c==='/' && top!=='>' && s[i]==='*') {
        const end=s.indexOf('*/',i+1);
        if (end<0) return -1;
        i=end+2;
      } else if (c==='/' && top!=='>' && s[i]==='/') {
        while (i<s.length && !/[\r\n]/.test(s[i])) i++;
      }
    }
    return -1;
  }
  function callEnd(s,i,templateEnd) {
    let end=match(call,s,i) || match(localCall,s,i);
    if (!end || end===templateEnd || (s[end]==='[' && s[i]!=='$' && !match(indexKey,s,end+1))) return 0;
    while (end>0 && end<s.length && end!==templateEnd) {
      if (s.startsWith('?.(',end) || s.startsWith('?.[',end)) end+=2;
      if ('([`'.includes(s[end])) end=balanced(s,end);
      else {
        const next=match(member,s,end);
        if (!next) break;
        end=next;
      }
    }
    return end;
  }

  function scan(s,reference) {
    const parts=[], controls=[];
    let i=0, templateEnd=-1, previousCallEnd=-1, prev=0, broken=false, plain='';
    while (i<s.length) {
      const c=s[i];
      let start=i, end=0;
      if (i===0 || s[i-1]==='\n' || s[i-1]==='\r') {
        const lineEnd=match(/[^\r\n]+/y,s,i);
        if (lineEnd && resource.test(s.slice(i,lineEnd).trim())) end=lineEnd;
      }
      if (end) { /* A resource row is a single opaque token. */ }
      else if (c==='\r' || c==='\n') end=i+(s.startsWith('\r\n',i)?2:1);
      else if (c==='`') {
        if (i===templateEnd) end=i+1;
        else if (s.startsWith('```',i)) {
          const close=s.indexOf('```',i+3);
          end=close<0 ? -1 : close+3;
        } else {
          end=balanced(s,i);
          if (end>0) {
            const raw=s.slice(i+1,end-1);
            const display=reference?.controls[controls.length]==='`';
            if ((display || japanese.test(raw)) && !code.test(raw)) { templateEnd=end-1; end=i+1; }
          }
        }
      } else if ('$#%'.includes(c) && s[i+1]==='{') end=balanced(s,i+1);
      else if ('\\\x1b¥￥'.includes(c)) {
        end=match(escape,s,i);
        if (end && s[end-1]==='$' && s[end]==='{') end=balanced(s,end);
        else if (end && '[<('.includes(s[end]) && /[a-z0-9]/i.test(s[end-1])) end=balanced(s,end);
      } else if (c==='<' && match(tag,s,i)) end=balanced(s,i);
      else if ('{}%控⟦Z'.includes(c)) end=match(atom,s,i);
      if (!end && (c==='$' || ((!i || !/[\w$.]/.test(s[i-1])) &&
          (/[A-Za-z_]/.test(c) || (localStart.test(c) && (!i || !localStart.test(s[i-1])))))))
      {
        end=callEnd(s,i,templateEnd);
        if (i===previousCallEnd && end>i+1 && 'とや'.includes(c) && localStart.test(s[i+1])) start++;
        previousCallEnd=end;
        const expected=reference?.controls[controls.length];
        if (end>i && expected && localStart.test(expected[0])) {
          const at=end-expected.length;
          if (at>i && s.startsWith(expected,at) && [...s.slice(i,at)].every(ch=>localStart.test(ch))) start=at;
        }
      }
      if (!end) end=match(symbol,s,i);
      if (!end) { i++; continue; }
      if (end<0) { broken=true; end=s.length; }
      const token=s.slice(start,end), part=s.slice(prev,start);
      parts.push(part);
      controls.push(token);
      plain+=part+(/^[\r\n]/.test(token) ? token : ' '+(token.match(/\r\n?|\n/g)||[]).join(''));
      prev=i=end;
    }
    parts.push(s.slice(prev));
    return {parts,controls,plain:plain+s.slice(prev),broken};
  }

  // Work in normalized lookup units only. Never normalize a source key or a script.
  const units = s => Array.from(s.matchAll(/[\uff01-\uff5e]|[\uff66-\uff9d][\uff9e\uff9f]?|.[\u3099\u309a]|./gsu),
    m=>({raw:m[0], key:m[0].length>1 || /[\uff01-\uff9f]/.test(m[0]) ? m[0].normalize('NFKC') : m[0]}));
  const word = x => !!x && /^\w$/.test(x.key);
  function validate(key,value) {
    const parts=Array.isArray(value)?value:[value];
    if (parts.length<1 || parts.length>3 || (parts.length===3 && parts[2]!=='lock') ||
        [key,...parts].some(s=>typeof s!=='string' || /[\r\n\0]|<\/?think>/i.test(s)) ||
        !key.trim() || !parts[0].trim()) throw Error('词条需要原文和译文。可选填备注，第三项只能是 "lock"。');
    if (parts[2]==='lock' && (scan(key).controls.length || scan(parts[0]).controls.length))
      throw Error('锁定的专名请只填显示文字，控制符、调用和特殊符号由程序自动保护。');
    return parts;
  }
  function dictionary(dict) {
    const index=new Map();
    for (const [key,value] of Object.entries(dict)) {
      const [target,,lock]=validate(key,value);
      let node=index;
      for (const piece of units(key)) {
        if (!node.has(piece.key)) node.set(piece.key,new Map());
        node=node.get(piece.key);
      }
      if (!node.has(null)) node.set(null,new Map());
      node.get(null).set(key,[key,target,lock==='lock']);
    }
    return source => {
      const matches=[];
      if (!index.size) return matches;
      for (const segment of source.parts) {
        const pieces=units(segment);
        for (let i=0;i<pieces.length;) {
          let node=index, raw='', match, next;
          for (let j=i;j<pieces.length;j++) {
            node=node.get(pieces[j].key);
            if (!node) break;
            raw+=pieces[j].raw;
            const forms=node.get(null);
            if (!forms || (word(pieces[i-1]) && word(pieces[i])) || (word(pieces[j]) && word(pieces[j+1]))) continue;
            const term=forms.get(raw) || (forms.size===1 && forms.values().next().value);
            if (term) { match=term; next=j+1; }
          }
          if (match) { matches.push(match); i=next; }
          else i++;
        }
      }
      return matches;
    };
  }
  function missed(source,target,lookup) {
    if (!lookup) return null;
    const terms=lookup(source);
    if (!terms.length) return null;
    // Locked names are restored in order, in the same gap between game tokens.
    // Consume each occurrence once so a longer name cannot also satisfy a shorter one.
    const locked=terms.filter(t=>t[2]);
    if (locked.length) {
      const names=[...new Set(locked.map(t=>t[1]))].sort((a,b)=>b.length-a.length);
      for (let i=0;i<Math.max(source.parts.length,target.parts.length);i++) {
        const expected=source.parts.length===1 && i===0 ? locked :
          lookup({parts:[source.parts[i] || '']}).filter(t=>t[2]);
        const text=target.parts[i] || '';
        let next=0;
        for (let j=0;j<text.length;) {
          const found=names.find(name=>text.startsWith(name,j));
          if (!found) { j++; continue; }
          const wanted=expected[next++];
          if (!wanted) return locked.find(t=>t[1]===found).slice(0,2);
          if (found!==wanted[1]) return wanted.slice(0,2);
          j+=found.length;
        }
        if (next<expected.length) return expected[next].slice(0,2);
      }
    }
    for (const term of terms)
      if (!term[2] && !target.parts.some(part=>part.includes(term[1]))) return term.slice(0,2);
    return null;
  }
  // Only standalone language selectors and short Latin annotations are automatic locks.
  const language=/^(?:日本語|にほんご|日本语|中文|简体中文|簡體中文|繁体中文|繁體中文|中文[（(][简簡繁][体體][）)]|中文[（(][簡简繁][）)]|中国語[（(][簡繁]体字?[）)]|英語|英语|English|Japanese|한국어|韓国語|Français|Español|Deutsch|Italiano|Português|Русский)$/;
  const alias=/[（(][ \t　]*([A-Za-zＡ-Ｚａ-ｚ][A-Za-zＡ-Ｚａ-ｚ0-9０-９.'’＆&＋+·_-]{0,31}(?:[ 　][A-Za-zＡ-Ｚａ-ｚ0-9０-９.'’＆&＋+·_-]{1,24}){0,3})[ \t　]*[）)]/g;
  function languageSelector(parsed) {
    return !!parsed.plain.trim() && parsed.plain.split(/\r\n?|\n/).every(s=>!s.trim() || language.test(s.trim()));
  }
  function nameLabel(line) {
    const m=line.matchAll(alias).next().value;
    if (!m || !m.index || m.index+m[0].length!==line.length) return null;
    return {name:line.slice(0,m.index).trim(),alias:m[1]};
  }
  function nameChanged(left,right,lookup) {
    if (left.plain===right.plain) return '';
    const rows=right.plain.split(/\r\n?|\n/);
    const explicit=(s,line)=>lookup && (lookup({parts:[s]}).some(term=>term[2]) ||
      lookup({parts:[line]}).some(term=>term[2] && term[0].includes(s)));
    for (const [i,line] of left.plain.split(/\r\n?|\n/).entries()) {
      const label=line.trim(), dest=rows[i] || '';
      if (language.test(label) && label!==dest.trim() && !explicit(label,line)) return label;
      const aliases=Array.from(dest.matchAll(alias),m=>m[1]);
      let next=0;
      for (const match of line.matchAll(alias)) {
        if (explicit(match[0],line)) continue;
        const index=aliases.indexOf(match[1],next);
        if (index<0) return match[1];
        next=index+1;
      }
    }
    return '';
  }

  // Compare bounds with their operands. Control arguments are already absent from plain.
  const narrow = line => line.replace(/[０-９，．％－＋：～＜＞＝]/g,c=>String.fromCharCode(c.charCodeAt(0)-0xfee0))
    .replace(/−/g,'-').replace(/\u3000/g,' ');
  const qty=/(?:[0-9]{1,3}(?:,[0-9]{3})+(?![0-9])|[0-9]+)(?:\.[0-9]+)?(?:[ \t]*%)?/g;
  // Alternatives must correspond to operators, including empty captures.
  const operators=["ge","le","lt","gt","eq","ne"];
  const unit=String.raw`(?:ターン|レベル|ポイント|時間|小时|小時|秒钟|秒鐘|分钟|分鐘|回合|[点點分枚張张回次人名位把個个件本匹日天秒時时岁歳歲円元级級层層階倍体體颗顆种種万萬年月台只隻连連]|[Ll][Vv]\.?|[HhMm][Pp])?`;
  const before=new RegExp('(?:'+
    '(大[于於]等[于於]|(?:大[于於]|高[于於]|超[过過])或等[于於]|(?:等[于於]|[达達]到)或(?:超[过過]|大[于於]|高[于於])|不[小低少][于於]|(?:至少|最少)(?:需要?|要)?(?:持有|[拥擁]?有|收集|[获獲]得|[击擊][败敗]|[达達]到)?|[达達]到?|[满滿]|>=|[≥≧])|'+
    '(小[于於]等[于於]|(?:小[于於]|低[于於]|少[于於])或等[于於]|等[于於]或(?:小[于於]|低[于於]|少[于於])|不[大高多][于於]|不超[出过過]|(?:至多|最多)(?:能|只?可(?:以)?)?(?:持有|[拥擁]?有|收集|[获獲]得|[携攜][带帶]|使用)?|<=|[≤≦])|'+
    '(未[达達]到?|[未不][满滿満]|不到|不足|[少低小][于於]|<)|'+
    '([高大多][于於]|超[过過]|>)|'+
    '(ちょうど|丁度|ぴったり|(?:恰好|刚好|剛好|正好|恰巧)(?:[为為是])?|等[于於]|==)|'+
    '(不等[于於]|!=|≠)'+')$');
  const after=new RegExp('^'+unit+' *(?:'+
    '((?:或|及|か|和)?以上|起步|を下回ら(?:ない|ず))|'+
    '((?:或|及|か|和)?(?:以下|以內|以内)|を超え(?:ない|ず|ません))|'+
    '(未[満满滿]|を下回|に満たな)|'+
    '(を[超越]え|を上回|超(?!过|過))|'+
    '(ちょうど|丁度|ぴったり)|'+
    '(ではない|でない)'+')');
  const join=new RegExp('^'+unit+' *((?:~|〜|至|到|から|[-–—]|:|比))$');
  const relation=m=>m && operators[m.slice(1).findIndex(Boolean)];
  const factsCache=new WeakMap();
  function facts(parsed) {
    if (factsCache.has(parsed)) return factsCache.get(parsed);
    const rows=parsed.plain.split(/\r\n?|\n/).map(line=>{
      const text=narrow(line).replace(/\t/g,' '), rules=[], numbers=[], sensitive=[];
      let prev='', end=0;
      for (const m of text.matchAll(qty)) {
        const i=m.index, gap=text.slice(Math.max(end,i-24),i).trim();
        const link=prev && i-end<=24 && join.exec(gap);
        const sign=!link && /[+-]$/.test(gap)?gap.slice(-1):'';
        const first=relation(before.exec(gap.slice(0,gap.length-sign.length).trimEnd()));
        end=i+m[0].length;
        const last=relation(after.exec(text.slice(end,end+24).trimStart()));
        const value=sign+m[0].replace(/[, ]/g,'');
        numbers.push(value);
        if (link) rules.push((/[:比]/.test(link[1])?'ratio':'range')+prev+'|'+value);
        if (first) rules.push(first+value);
        if (last && last!==first) rules.push(last+value);
        if (sign || value.endsWith('%')) sensitive.push(value);
        prev=value;
      }
      return {rules:rules.sort().join('/'), sensitive:sensitive.sort().join('/'),
        count:numbers.length, numbers:numbers.sort().join('|')};
    });
    factsCache.set(parsed,rows);
    return rows;
  }
  const digit=/[0-9０-９]/;
  // Import enforces the runtime checks. Manual review distinguishes a changed
  // comparison from a changed quantity, without duplicate alerts for percentages.
  function meaningChanged(left,right,strict=false) {
    if (left.plain===right.plain || !digit.test(left.plain)) return false;
    const dest=facts(right);
    return facts(left).some((a,i)=>{
      const b=dest[i];
      return !!(a.rules && a.rules!==b?.rules || strict && (
        a.sensitive && a.sensitive!==b?.sensitive ||
        a.count && a.count===b?.count && a.numbers!==b.numbers));
    });
  }
  function numbersChanged(left,right) {
    if (left.plain===right.plain || !digit.test(left.plain) && !digit.test(right.plain)) return false;
    const a=facts(left), b=facts(right);
    return a.length===b.length && a.some((r,i)=>r.numbers!==b[i].numbers);
  }
  function quotesChanged(left,right) {
    const outline=s=>(s.match(/[「」『』]/g)||[]).join('');
    return outline(left.plain)!==outline(right.plain);
  }
  // Flag a possible vocative only for direct requests with a known, visible name.
  // "ミカ、リナ、二人とも来て" can address several people. Never rewrite it.
  function addressTerm(line,lookup) {
    const m=/^\s*[「『“]?([^\s、]{1,24})、.+(?:て|で)(?:ね|よ|ください)?[。？！!?…」』]*$/.exec(line);
    if (!m) return null;
    const hits=lookup({parts:[m[1]]});
    return hits.length===1 && hits[0][0].normalize('NFKC')===m[1].normalize('NFKC') ? hits[0] : null;
  }
  function addressMoved(left,right,lookup) {
    if (!lookup || !left.plain.includes('、')) return false;
    const target=right.plain.split(/\r\n?|\n/);
    return left.plain.split(/\r\n?|\n/).some((line,i)=>{
      const term=addressTerm(line,lookup);
      if (!term) return false;
      const name=term[1], translated=(target[i]||'').replace(/^\s*[「『“"]?\s*/,'');
      return translated.includes(name) &&
        (!translated.startsWith(name) || !/^[\s，、,：:！？!?…～~]/.test(translated.slice(name.length)));
    });
  }
  // A visible-width estimate in half-width units. A cache has neither the
  // game's font metrics nor the runtime values of variables. Never reflow it.
  function widthWarning(parsed,limit) {
    if (!(limit>0)) return '';
    let current=0, widest=0, line=1, longest=1;
    for (let i=0;i<parsed.parts.length;i++) {
      for (const ch of parsed.parts[i]) {
        if (/[\p{M}\u200b-\u200f\ufeff]/u.test(ch)) continue;
        current+=ch==='\t'?4:/[\x20-\x7e\uff61-\uff9f]/.test(ch)?1:2;
      }
      const token=parsed.controls[i];
      if (token && (match(symbol,token,0) || /^<sprite\b/i.test(token) || /^[\\\x1b¥￥]I\[/i.test(token))) current+=2;
      if (token==='%%') current++;
      if (current>widest) { widest=current; longest=line; }
      if (token && (/^[\r\n]/.test(token) || /^<br\s*\/?>$/i.test(token) || token==='\\n')) { current=0; line++; }
    }
    return widest>limit*2 ? '第 '+longest+' 行约 '+widest/2+' 字，参考上限 '+limit : '';
  }
  return {scan,validate,dictionary,missed,languageSelector,nameLabel,nameChanged,meaningChanged,numbersChanged,quotesChanged,addressTerm,addressMoved,widthWarning,japanese,resource};
})();
if (typeof module!=='undefined') module.exports=GameSyntax;
