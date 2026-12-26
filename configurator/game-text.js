'use strict';

// Parse literal game syntax without executing expressions. The Python / C# tests share game-syntax.json.
const GameSyntax = (() => {
  const japanese = /[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff\uff66-\uff9f]/;
  const resource = /(?:^|[/\\])(?:audio|img|movies|fonts|pictures|bgm|bgs|se|me)[/\\]|\.(?:(?![0-9]{3}$)[a-z0-9]{3}|jpeg|webp|webm|rpgmvp|rpgmvo|rpgmvm|ogg_|png_|m4a_|json|asset|prefab|unity|bundle)$/i;
  const pairs = {'(':')','[':']','{':'}','<':'>'};
  const quotes = "'\"`";
  const atom = /控制符【\d+】|⟦[SM]\d+⟧|\{\{[\w.:-]+\}\}|ZM[A-Z]Z|\{\w+(?:,-?\d+)?(?::[^{}\r\n]+)?\}|%%|%(?:\d+\$)?[-+0]?\d*(?:\.\d+)?[sSdDifFuxX]|%\d+/y;
  const escape = /[\\\x1b¥￥](?:[A-Za-z_][A-Za-z_0-9]*|[{}\\$.|<>^!`])/y;
  const call = /\$?[A-Za-z_]\w*(?:\??\.[A-Za-z_$][\w$]*)*(?=(?:\?\.)?[\[(]|`)/y;
  const member = /(?:\?\.|\.)[A-Za-z_$][A-Za-z0-9_$]*/y;
  const tag = /<\/?(?:b|i|s|u|br|color|size|font|style|link|sprite|mark|pos|alpha|align|material|voffset|space|nobr|noparse|sub|sup|quad|indent|cspace|mspace|line-height|rotate|width|margin|gradient|ruby|rt)(?=[\s=>/])|<#[0-9a-f]{3,8}>/iy;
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
    let end=match(call,s,i);
    if (!end || end===templateEnd || (s[end]==='[' && s[i]!=='$' && !quotes.includes(s[end+1]))) return 0;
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
    let i=0, templateEnd=-1, prev=0, broken=false, plain='';
    while (i<s.length) {
      const c=s[i], start=i;
      let end=0;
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
      else if ('{%控⟦Z'.includes(c)) end=match(atom,s,i);
      if (!end && (c==='$' || (/[A-Za-z_]/.test(c) && (!i || !/[\w$.]/.test(s[i-1]))))) end=callEnd(s,i,templateEnd);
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
  return {scan,validate,dictionary,missed,japanese,resource};
})();
if (typeof module!=='undefined') module.exports=GameSyntax;
